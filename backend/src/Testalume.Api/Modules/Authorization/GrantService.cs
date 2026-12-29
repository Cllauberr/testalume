using Microsoft.EntityFrameworkCore;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization.Domain;

namespace Testalume.Modules.Authorization;

/// <summary>Concessões administrativas feitas fora da API pública, sempre auditadas.</summary>
public sealed class GrantService(TestalumeDbContext context, ModuleKeys modules, TimeProvider time)
{
    public async Task GrantRoleAsync(
        string email, string role, string? moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        if (role == Roles.Member || !Roles.All.Contains(role))
        {
            throw new ArgumentException($"Unknown or automatic role: {role}.");
        }

        if (role == Roles.PlatformAdmin ? moduleKey is not null : !modules.IsKnown(moduleKey))
        {
            throw new ArgumentException("PlatformAdmin is global; other roles require a known module.");
        }

        var userId = await FindUserAsync(email, cancellationToken);
        if (await context.ScopedRoleAssignments.AnyAsync(
            a => a.UserId == userId && a.Role == role && a.ModuleKey == moduleKey && a.RevokedAt == null,
            cancellationToken))
        {
            return;
        }

        context.ScopedRoleAssignments.Add(new ScopedRoleAssignment
        {
            UserId = userId,
            Role = role,
            ModuleKey = moduleKey,
            GrantedAt = time.GetUtcNow(),
            Justification = justification
        });
        Audit("role.grant", userId, $"{role} {moduleKey ?? "global"}: {justification}");
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RevokeRoleAsync(
        string email, string role, string? moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        var userId = await FindUserAsync(email, cancellationToken);
        var assignments = await context.ScopedRoleAssignments
            .Where(a => a.UserId == userId && a.Role == role && a.ModuleKey == moduleKey && a.RevokedAt == null)
            .ToListAsync(cancellationToken);
        if (assignments.Count == 0)
        {
            return;
        }

        if (role == Roles.PlatformAdmin && !await context.ScopedRoleAssignments.AnyAsync(
            a => a.Role == Roles.PlatformAdmin && a.UserId != userId && a.RevokedAt == null, cancellationToken))
        {
            throw new InvalidOperationException("The last active PlatformAdmin cannot be removed.");
        }

        assignments.ForEach(a => a.RevokedAt = time.GetUtcNow());
        Audit("role.revoke", userId, $"{role} {moduleKey ?? "global"}: {justification}");
        if (role == Roles.EditorialAdmin)
        {
            // Sem isto, devolver o papel no futuro reativaria as permissões antigas.
            var permissions = await context.ScopedPermissionAssignments
                .Where(a => a.UserId == userId && a.ModuleKey == moduleKey && a.RevokedAt == null)
                .ToListAsync(cancellationToken);
            permissions.ForEach(a => a.RevokedAt = time.GetUtcNow());
            foreach (var permission in permissions.Select(a => a.Permission).Distinct())
            {
                Audit("permission.revoke", userId, $"{permission} {moduleKey}: {justification}");
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task GrantPermissionAsync(
        string email, string permission, string moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        ValidatePermission(permission, moduleKey);
        var userId = await FindUserAsync(email, cancellationToken);
        if (!await context.ScopedRoleAssignments.AnyAsync(
            a => a.UserId == userId && a.Role == Roles.EditorialAdmin && a.ModuleKey == moduleKey && a.RevokedAt == null,
            cancellationToken))
        {
            throw new InvalidOperationException("Individual permissions require an active EditorialAdmin role in the same module.");
        }

        if (await context.ScopedPermissionAssignments.AnyAsync(
            a => a.UserId == userId && a.Permission == permission && a.ModuleKey == moduleKey && a.RevokedAt == null,
            cancellationToken))
        {
            return;
        }

        context.ScopedPermissionAssignments.Add(new ScopedPermissionAssignment
        {
            UserId = userId,
            Permission = permission,
            ModuleKey = moduleKey,
            GrantedAt = time.GetUtcNow(),
            Justification = justification
        });
        Audit("permission.grant", userId, $"{permission} {moduleKey}: {justification}");
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RevokePermissionAsync(
        string email, string permission, string moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        ValidatePermission(permission, moduleKey);
        var userId = await FindUserAsync(email, cancellationToken);
        var assignments = await context.ScopedPermissionAssignments
            .Where(a => a.UserId == userId && a.Permission == permission && a.ModuleKey == moduleKey && a.RevokedAt == null)
            .ToListAsync(cancellationToken);
        if (assignments.Count == 0)
        {
            return;
        }

        assignments.ForEach(a => a.RevokedAt = time.GetUtcNow());
        Audit("permission.revoke", userId, $"{permission} {moduleKey}: {justification}");
        await context.SaveChangesAsync(cancellationToken);
    }

    private static void Validate(string justification) => ArgumentException.ThrowIfNullOrWhiteSpace(justification);

    private void ValidatePermission(string permission, string moduleKey)
    {
        if (!Permissions.IndividuallyGrantable.Contains(permission) || !modules.IsKnown(moduleKey))
        {
            throw new ArgumentException("Only review and appeal permissions are individual, within a known module.");
        }
    }

    private async Task<Guid> FindUserAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = email.ToUpperInvariant();
        return await context.Users
            .Where(u => u.NormalizedEmail == normalized && u.EmailConfirmed)
            .Select(u => (Guid?)u.Id)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ArgumentException("No verified account uses this e-mail.");
    }

    private void Audit(string action, Guid userId, string details) =>
        context.AdministrativeAuditEvents.Add(new AdministrativeAuditEvent
        {
            Actor = $"cli:{Environment.UserName}",
            Action = action,
            TargetUserId = userId,
            Details = details,
            CreatedAt = time.GetUtcNow()
        });
}
