using MediatR;
using Microsoft.AspNetCore.Identity;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Data;

namespace TixHub.Identity.GrantRole;

/// <summary>An administrator grants the Organizer or Gate Staff role (US-1.2). Granting it twice changes nothing.</summary>
internal sealed class GrantRoleHandler(UserManager<User> users) : IRequestHandler<GrantRoleCommand, Result>
{
    public async Task<Result> Handle(GrantRoleCommand command, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(command.UserId.ToString());
        if (user is null)
        {
            return Error.NotFound("User not found");
        }

        if (!await users.IsInRoleAsync(user, command.Role))
        {
            await users.AddToRoleAsync(user, command.Role);
        }

        return Result.Success();
    }
}
