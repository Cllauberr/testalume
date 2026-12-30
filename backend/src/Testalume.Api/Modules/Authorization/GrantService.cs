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

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var userId = await LockUserAsync(email, cancellationToken);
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
        if (role == Roles.EditorialAdmin)
        {
            // Concessões anteriores à exigência do papel voltariam a valer com ele.
            await EndPermissionsAsync(userId, moduleKey!, justification, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RevokeRoleAsync(
        string email, string role, string? moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (role == Roles.PlatformAdmin)
        {
            // Trava comum a todas as contas, sempre antes da trava da conta: a próxima revogação só confere
            // se resta outro administrador depois que a anterior terminar.
            await context.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtext({Roles.PlatformAdmin}))", cancellationToken);
        }

        var userId = await LockUserAsync(email, cancellationToken);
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
            await EndPermissionsAsync(userId, moduleKey!, justification, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task GrantPermissionAsync(
        string email, string permission, string moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        ValidatePermission(permission, moduleKey);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var userId = await LockUserAsync(email, cancellationToken);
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
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RevokePermissionAsync(
        string email, string permission, string moduleKey, string justification, CancellationToken cancellationToken = default)
    {
        Validate(justification);
        ValidatePermission(permission, moduleKey);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var userId = await LockUserAsync(email, cancellationToken);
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
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EndPermissionsAsync(
        Guid userId, string moduleKey, string justification, CancellationToken cancellationToken)
    {
        var permissions = await context.ScopedPermissionAssignments
            .Where(a => a.UserId == userId && a.ModuleKey == moduleKey && a.RevokedAt == null)
            .ToListAsync(cancellationToken);
        permissions.ForEach(a => a.RevokedAt = time.GetUtcNow());
        foreach (var permission in permissions.Select(a => a.Permission).Distinct())
        {
            Audit("permission.revoke", userId, $"{permission} {moduleKey}: {justification}");
        }
    }

    private static void Validate(string justification) => ArgumentException.ThrowIfNullOrWhiteSpace(justification);

    private void ValidatePermission(string permission, string moduleKey)
    {
        if (!Permissions.IndividuallyGrantable.Contains(permission) || !modules.IsKnown(moduleKey))
        {
            throw new ArgumentException("Only review and appeal permissions are individual, within a known module.");
        }
    }

    /// <summary>
    /// Trava a conta até o fim da transação: comandos simultâneos para a mesma pessoa rodam um de cada vez.
    /// </summary>
    private async Task<Guid> LockUserAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = email.ToUpperInvariant();
        var ids = await context.Database
            .SqlQuery<Guid>($"""
                SELECT "Id" FROM "AspNetUsers"
                WHERE "NormalizedEmail" = {normalized} AND "EmailConfirmed"
                FOR NO KEY UPDATE
                """)
            .ToListAsync(cancellationToken);
        return ids is [var id] ? id : throw new ArgumentException("No verified account uses this e-mail.");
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
