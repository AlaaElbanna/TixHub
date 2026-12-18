using MediatR;
using Microsoft.EntityFrameworkCore;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Data;

namespace TixHub.Identity.SearchUsers;

/// <summary>Lets an administrator find a user by part of their email, to grant them a role.</summary>
internal sealed class SearchUsersHandler(IdentityDb db) : IRequestHandler<SearchUsersQuery, Result<SearchUsersResponse>>
{
    private const int MaxResults = 20;

    public async Task<Result<SearchUsersResponse>> Handle(SearchUsersQuery query, CancellationToken cancellationToken)
    {
        var term = query.Email!.Trim();

        // A read only: project straight to what the screen needs, no tracking.
        var users = await db.Users
            .AsNoTracking()
            .Where(u => u.Email!.Contains(term))
            .OrderBy(u => u.Email)
            .Take(MaxResults)
            .Select(u => new UserSummary(
                u.Id,
                u.Email!,
                u.FullName,
                db.UserRoles
                    .Where(ur => ur.UserId == u.Id)
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!)
                    .OrderBy(name => name)
                    .ToList()))
            .ToListAsync(cancellationToken);

        return new SearchUsersResponse(users);
    }
}
