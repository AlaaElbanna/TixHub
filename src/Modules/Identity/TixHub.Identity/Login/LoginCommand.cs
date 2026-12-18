using MediatR;
using TixHub.BuildingBlocks.Results;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Login;

internal sealed record LoginCommand(string Email, string Password) : IRequest<Result<TokenPair>>;
