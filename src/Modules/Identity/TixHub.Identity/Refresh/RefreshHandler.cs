using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Data;
using TixHub.Identity.Domain;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Refresh;

/// <summary>
/// Exchanges a refresh token for a new pair. Each refresh token works once. A token used a
/// second time means it may have been copied, so every token of that user is revoked.
/// </summary>
internal sealed class RefreshHandler(IdentityDb db, UserManager<User> users, TokenIssuer tokens, TimeProvider clock)
    : IRequestHandler<RefreshCommand, Result<TokenPair>>
{
    private static readonly Error InvalidToken =
        Error.Unauthorized("refresh_token_invalid", "Your session has ended. Sign in again");

    public async Task<Result<TokenPair>> Handle(RefreshCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            return InvalidToken;
        }

        var hash = RefreshToken.Hash(command.RefreshToken);
        var token = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is null)
        {
            return InvalidToken;
        }

        var now = clock.GetUtcNow();
        if (token.WasUsedOrRevoked)
        {
            await RevokeAllAsync(token.UserId, now, cancellationToken);
            return InvalidToken;
        }

        if (token.IsExpired(now))
        {
            return InvalidToken;
        }

        // Mark the token used only if nobody else did first, so two requests cannot both use it.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == token.Id && t.UsedAt == null && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), cancellationToken);
        if (claimed == 0)
        {
            await RevokeAllAsync(token.UserId, now, cancellationToken);
            return InvalidToken;
        }

        var user = await users.FindByIdAsync(token.UserId.ToString());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            return InvalidToken;
        }

        return await tokens.IssueAsync(user, cancellationToken);
    }

    private Task<int> RevokeAllAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
}
