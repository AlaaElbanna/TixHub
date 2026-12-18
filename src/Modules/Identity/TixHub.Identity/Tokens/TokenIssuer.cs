using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TixHub.Identity.Contracts;
using TixHub.Identity.Data;
using TixHub.Identity.Domain;

namespace TixHub.Identity.Tokens;

internal sealed record TokenPair(
    string AccessToken, DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

/// <summary>Issues an access token and a stored refresh token. Used by Login and Refresh.</summary>
internal sealed class TokenIssuer(
    IdentityDb db, UserManager<User> users, IOptions<JwtOptions> options, TimeProvider clock)
{
    public async Task<TokenPair> IssueAsync(User user, CancellationToken cancellationToken)
    {
        var jwt = options.Value;
        var now = clock.GetUtcNow();
        var roles = await users.GetRolesAsync(user);

        var claims = new List<Claim>
        {
            new(TokenClaims.UserId, user.Id.ToString()),
            new(TokenClaims.Email, user.Email ?? string.Empty),
            new(TokenClaims.Name, user.FullName),
        };
        claims.AddRange(roles.Select(role => new Claim(TokenClaims.Role, role)));

        var accessExpiresAt = now.AddMinutes(jwt.AccessTokenMinutes);
        var accessToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = accessExpiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey(jwt), SecurityAlgorithms.HmacSha256),
        });

        var (refreshToken, refreshValue) = RefreshToken.Issue(user.Id, now, TimeSpan.FromDays(jwt.RefreshTokenDays));
        db.RefreshTokens.Add(refreshToken);
        await db.SaveChangesAsync(cancellationToken);

        return new TokenPair(accessToken, accessExpiresAt, refreshValue, refreshToken.ExpiresAt);
    }

    public static SymmetricSecurityKey SigningKey(JwtOptions jwt) => new(Encoding.UTF8.GetBytes(jwt.SigningKey));
}
