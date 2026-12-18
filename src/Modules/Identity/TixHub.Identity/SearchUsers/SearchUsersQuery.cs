using MediatR;
using TixHub.BuildingBlocks.Results;

namespace TixHub.Identity.SearchUsers;

internal sealed record SearchUsersQuery(string? Email) : IRequest<Result<SearchUsersResponse>>;

internal sealed record SearchUsersResponse(IReadOnlyList<UserSummary> Users);

internal sealed record UserSummary(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles);
