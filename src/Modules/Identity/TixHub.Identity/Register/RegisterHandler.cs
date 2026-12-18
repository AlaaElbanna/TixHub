using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Contracts;
using TixHub.Identity.Data;

namespace TixHub.Identity.Register;

/// <summary>Creates a user with the Customer role (US-1.1).</summary>
internal sealed class RegisterHandler(IdentityDb db, UserManager<User> users)
    : IRequestHandler<RegisterCommand, Result<RegisterResponse>>
{
    private static readonly Error EmailTaken =
        Error.Conflict("email_taken", "An account with this email already exists");

    public async Task<Result<RegisterResponse>> Handle(RegisterCommand command, CancellationToken cancellationToken)
    {
        var user = new User
        {
            Id = Guid.CreateVersion7(),
            UserName = command.Email,
            Email = command.Email,
            FullName = command.FullName.Trim(),
        };

        // The user and their role are saved together, or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var created = await users.CreateAsync(user, command.Password);
            if (!created.Succeeded)
            {
                return IsDuplicate(created)
                    ? EmailTaken
                    : Error.Validation(new Dictionary<string, string[]>
                    {
                        ["password"] = created.Errors.Select(e => e.Description).ToArray(),
                    });
            }

            await users.AddToRoleAsync(user, Roles.Customer);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Two registrations with the same email at the same moment: the unique index decides.
            return EmailTaken;
        }

        return new RegisterResponse(user.Id);
    }

    private static bool IsDuplicate(IdentityResult result) =>
        result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName");
}
