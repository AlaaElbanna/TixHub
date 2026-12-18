using MediatR;
using TixHub.BuildingBlocks.Results;

namespace TixHub.Identity.Register;

internal sealed record RegisterCommand(string Email, string Password, string FullName) : IRequest<Result<RegisterResponse>>;

internal sealed record RegisterResponse(Guid UserId);
