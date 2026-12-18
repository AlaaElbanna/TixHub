using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TixHub.BuildingBlocks.Http;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Login;

internal sealed record AccessTokenResponse(string AccessToken, DateTimeOffset ExpiresAt);

internal static class LoginEndpoint
{
    public static void Map(IEndpointRouteBuilder auth) =>
        auth.MapPost("/login", async (LoginCommand command, ISender sender, HttpResponse response, CancellationToken ct) =>
        {
            var result = await sender.Send(command, ct);
            if (!result.IsSuccess)
            {
                return result.ToProblem();
            }

            var tokens = result.Value;
            RefreshCookie.Set(response, tokens.RefreshToken, tokens.RefreshTokenExpiresAt);
            return Results.Ok(new AccessTokenResponse(tokens.AccessToken, tokens.AccessTokenExpiresAt));
        })
        .AllowAnonymous()
        .WithName("Login");
}
