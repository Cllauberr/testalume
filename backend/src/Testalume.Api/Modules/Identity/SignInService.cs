using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Testalume.Infrastructure.Api;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Identity.Domain;

namespace Testalume.Modules.Identity;

/// <summary>Login, segundo fator e cadastro de TOTP.</summary>
public sealed class SignInService(
    UserManager<AppUser> users,
    TestalumeDbContext context,
    TokenService tokens,
    IPasswordHasher<AppUser> hasher,
    TimeProvider time)
{
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RecentAuthentication = TimeSpan.FromMinutes(10);
    private static readonly string DummyHash = new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString());

    public async Task<object> SignInAsync(CredentialsRequest request, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is not { EmailConfirmed: true, PasswordHash: not null } || await users.IsLockedOutAsync(user))
        {
            // Mantém o custo parecido quando a conta não pode autenticar.
            hasher.VerifyHashedPassword(new AppUser(), DummyHash, request.Password);
            throw ApiException.Unauthorized();
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await RegisterFailureAsync(user, cancellationToken);
            throw ApiException.Unauthorized();
        }

        if (await users.GetTwoFactorEnabledAsync(user))
        {
            // Outras tentativas podem ter bloqueado a conta enquanto a senha era conferida.
            if (!await Unlocked(user).AnyAsync(cancellationToken))
            {
                throw ApiException.Unauthorized();
            }

            // O contador de falhas só zera após o segundo fator.
            var token = OpaqueToken.Create();
            var expiresAt = time.GetUtcNow() + ChallengeLifetime;
            context.MfaChallenges.Add(new MfaChallenge { UserId = user.Id, TokenHash = OpaqueToken.Hash(token), ExpiresAt = expiresAt });
            await context.SaveChangesAsync(cancellationToken);
            return new MfaChallengeResponse("mfaRequired", token, expiresAt);
        }

        if (!await AcceptAsync(user, null, cancellationToken))
        {
            throw ApiException.Unauthorized();
        }

        var isAdmin = await context.ScopedRoleAssignments.AnyAsync(
            a => a.UserId == user.Id && a.RevokedAt == null && Roles.Administrative.Contains(a.Role), cancellationToken);
        return await tokens.CreateSessionAsync(user, false, isAdmin, cancellationToken);
    }

    public async Task<SessionTokensResponse> CompleteMfaAsync(MfaLoginRequest request, CancellationToken cancellationToken)
    {
        var hash = OpaqueToken.Hash(request.ChallengeToken);
        var challenge = await context.MfaChallenges.AsNoTracking()
            .SingleOrDefaultAsync(c => c.TokenHash == hash, cancellationToken)
            ?? throw ApiException.Unauthorized();
        var now = time.GetUtcNow();
        var consumed = await context.MfaChallenges
            .Where(c => c.Id == challenge.Id && c.ConsumedAt == null && c.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ConsumedAt, now), cancellationToken);
        var user = await users.FindByIdAsync(challenge.UserId.ToString());
        if (consumed == 0 || user is null || await users.IsLockedOutAsync(user))
        {
            throw ApiException.Unauthorized();
        }

        var valid = request.Method == "totp"
            ? await RedeemTotpAsync(user, request.Code, cancellationToken)
            : await RedeemRecoveryCodeAsync(user, request.Code, cancellationToken);
        if (!valid)
        {
            await RegisterFailureAsync(user, cancellationToken);
            throw ApiException.Unauthorized();
        }

        return await tokens.CreateSessionAsync(user, true, false, cancellationToken);
    }

    public async Task<TotpEnrollmentResponse> StartTotpAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var (user, session) = await RequireRecentSessionAsync(userId, sessionId, cancellationToken);
        if (user.TwoFactorEnabled)
        {
            throw ApiException.Conflict("TOTP is already enabled.");
        }

        await users.ResetAuthenticatorKeyAsync(user);
        await KeepSessionAsync(user, session, cancellationToken);

        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        var uri = $"otpauth://totp/TESTALUME:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer=TESTALUME&digits=6";
        return new TotpEnrollmentResponse(key, uri);
    }

    public async Task<RecoveryCodesResponse> ConfirmTotpAsync(
        Guid userId, Guid sessionId, string code, CancellationToken cancellationToken)
    {
        var (user, session) = await RequireRecentSessionAsync(userId, sessionId, cancellationToken);
        if (user.TwoFactorEnabled)
        {
            throw ApiException.Conflict("TOTP is already enabled.");
        }

        // A transação mantém a conta reservada: confirmações simultâneas esperam e encontram o segundo fator já alterado.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await RedeemTotpAsync(user, code, cancellationToken))
        {
            throw await Unlocked(user).AnyAsync(cancellationToken)
                ? ApiException.Invalid("The code is invalid.")
                : ApiException.Conflict("The account is temporarily locked. Try again later.", "account_locked");
        }

        await context.Entry(user).ReloadAsync(cancellationToken);
        if (user.TwoFactorEnabled || user.SecurityStamp != session.SecurityStamp)
        {
            throw ApiException.Conflict("The second factor changed in the meantime.");
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        session.MfaSatisfied = true;
        await KeepSessionAsync(user, session, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RecoveryCodesResponse(codes!.ToList());
    }

    private IQueryable<AppUser> Unlocked(AppUser user)
    {
        var now = time.GetUtcNow();
        return context.Users.Where(u => u.Id == user.Id && (u.LockoutEnd == null || u.LockoutEnd <= now));
    }

    // A contagem é feita pelo banco, em uma única atualização, para não perder tentativas simultâneas.
    // Trocar o ConcurrencyStamp impede que o Identity regrave por cima a contagem que leu antes.
    private Task<int> RegisterFailureAsync(AppUser user, CancellationToken cancellationToken)
    {
        var lockout = users.Options.Lockout;
        DateTimeOffset? lockoutEnd = time.GetUtcNow() + lockout.DefaultLockoutTimeSpan;
        return Unlocked(user).ExecuteUpdateAsync(set => set
            .SetProperty(u => u.LockoutEnd, u => u.AccessFailedCount + 1 >= lockout.MaxFailedAccessAttempts ? lockoutEnd : u.LockoutEnd)
            .SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1 >= lockout.MaxFailedAccessAttempts ? 0 : u.AccessFailedCount + 1)
            .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()), cancellationToken);
    }

    // Zera a contagem e confirma o acerto só se a conta não tiver sido bloqueada nesse meio-tempo.
    // Com TOTP, a mesma atualização registra o uso: em paralelo, só uma requisição avança o intervalo.
    private async Task<bool> AcceptAsync(AppUser user, long? totpStep, CancellationToken cancellationToken) =>
        await Unlocked(user)
            .Where(u => totpStep == null || u.LastTotpStep == null || u.LastTotpStep < totpStep)
            .ExecuteUpdateAsync(set => set
                .SetProperty(u => u.AccessFailedCount, 0)
                .SetProperty(u => u.LastTotpStep, u => totpStep ?? u.LastTotpStep)
                .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()), cancellationToken) == 1;

    private async Task<bool> RedeemTotpAsync(AppUser user, string code, CancellationToken cancellationToken) =>
        await users.GetAuthenticatorKeyAsync(user) is { } key
        && Totp.MatchStep(key, code, time.GetUtcNow()) is { } step
        && await AcceptAsync(user, step, cancellationToken);

    private async Task<bool> RedeemRecoveryCodeAsync(AppUser user, string code, CancellationToken cancellationToken)
    {
        // Sem confirmar a transação, o código volta a valer: um bloqueio simultâneo não pode gastá-lo.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!(await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded
            || !await AcceptAsync(user, null, cancellationToken))
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<(AppUser, AuthSession)> RequireRecentSessionAsync(
        Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await context.AuthSessions.SingleAsync(s => s.Id == sessionId, cancellationToken);
        if (time.GetUtcNow() - session.CreatedAt > RecentAuthentication)
        {
            throw ApiException.Unauthorized("Sign in again to change the second factor.", "reauthentication_required");
        }

        var user = await users.FindByIdAsync(userId.ToString()) ?? throw ApiException.Unauthorized();
        return (user, session);
    }

    // Alterar o segundo fator troca o security stamp e encerra as demais sessões.
    private async Task KeepSessionAsync(AppUser user, AuthSession session, CancellationToken cancellationToken)
    {
        session.SecurityStamp = user.SecurityStamp!;
        await context.SaveChangesAsync(cancellationToken);
    }
}
