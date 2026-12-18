using MediatR;
using Microsoft.EntityFrameworkCore;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Data;
using TixHub.Identity.Domain;

namespace TixHub.Identity.Logout;

/// <summary>
/// Ends the session on this browser by revoking its refresh token. Signing out twice, or
/// without a session, also succeeds: the result the user wants is already true.
/// </summary>
internal sealed class LogoutHandler(IdentityDb db, TimeProvider clock) : IRequestHandler<LogoutCommand, Result>
{
    public async Task<Result> Handle(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(command.RefreshToken))
        {
            var hash = RefreshToken.Hash(command.RefreshToken);
            var now = clock.GetUtcNow();
            await db.RefreshTokens
                .Where(t => t.TokenHash == hash && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        }

        return Result.Success();
    }
}
