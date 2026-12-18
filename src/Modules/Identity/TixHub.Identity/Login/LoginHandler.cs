using MediatR;
using Microsoft.AspNetCore.Identity;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Data;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Login;

internal sealed class LoginHandler(UserManager<User> users, TokenIssuer tokens)
    : IRequestHandler<LoginCommand, Result<TokenPair>>
{
    private static readonly Error InvalidCredentials =
        Error.Unauthorized("invalid_credentials", "Email or password is not correct");

    private static readonly Error AccountLocked =
        Error.Unauthorized("account_locked", "Too many failed attempts. Try again later");

    public async Task<Result<TokenPair>> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(command.Email);
        if (user is null)
        {
            // Spend the same time as a real check, so response time does not reveal which emails exist.
            users.PasswordHasher.HashPassword(new User(), command.Password);
            return InvalidCredentials;
        }

        if (await users.IsLockedOutAsync(user))
        {
            return AccountLocked;
        }

        if (!await users.CheckPasswordAsync(user, command.Password))
        {
            await users.AccessFailedAsync(user);
            return await users.IsLockedOutAsync(user) ? AccountLocked : InvalidCredentials;
        }

        await users.ResetAccessFailedCountAsync(user);
        return await tokens.IssueAsync(user, cancellationToken);
    }
}
