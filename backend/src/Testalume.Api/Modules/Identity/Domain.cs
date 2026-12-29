using Microsoft.AspNetCore.Identity;

namespace Testalume.Modules.Identity.Domain;

public sealed class AppUser : IdentityUser<Guid>
{
    public DateTimeOffset CreatedAt { get; init; }

    // Intervalo de 30 segundos do último código TOTP aceito; só um mais novo vale depois dele.
    public long? LastTotpStep { get; set; }
}

public sealed class AuthSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; init; }
    public required string SecurityStamp { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool MfaSatisfied { get; set; }
}

public sealed class RefreshToken
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid SessionId { get; init; }
    public AuthSession? Session { get; init; }
    public required string TokenHash { get; init; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public sealed class MfaChallenge
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; init; }
    public required string TokenHash { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? ConsumedAt { get; set; }
}
