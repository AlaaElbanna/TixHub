using MediatR;
using TixHub.BuildingBlocks.Results;

namespace TixHub.Identity.GrantRole;

internal sealed record GrantRoleCommand(Guid UserId, string Role) : IRequest<Result>;
