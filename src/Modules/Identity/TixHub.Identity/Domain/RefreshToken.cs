using System.Security.Cryptography;
using System.Text;

namespace TixHub.Identity.Domain;

/// <summary>
/// A long-lived token that is exchanged for a new access token. Only its hash is stored.
/// Each token can be used once; see docs/decisions/0006-authentication.md.
/// </summary>
internal sealed class RefreshToken
{
    private RefreshToken() { }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>Creates a token. The returned value goes to the client and is never stored.</summary>
    public static (RefreshToken Token, string Value) Issue(Guid userId, DateTimeOffset now, TimeSpan lifetime)
    {
        var value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var token = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = Hash(value),
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };

        return (token, value);
    }

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>True when the token was already used or revoked: someone may have copied it.</summary>
    public bool WasUsedOrRevoked => UsedAt is not null || RevokedAt is not null;

    public bool IsExpired(DateTimeOffset now) => ExpiresAt <= now;
}
