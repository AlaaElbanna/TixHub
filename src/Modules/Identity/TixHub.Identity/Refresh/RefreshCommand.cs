using MediatR;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Refresh;

internal sealed record RefreshCommand(string? RefreshToken) : IRequest<Result<TokenPair>>;
