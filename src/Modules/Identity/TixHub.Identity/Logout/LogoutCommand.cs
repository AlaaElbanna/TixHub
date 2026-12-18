using MediatR;
using TixHub.BuildingBlocks.Results;

namespace TixHub.Identity.Logout;

internal sealed record LogoutCommand(string? RefreshToken) : IRequest<Result>;
