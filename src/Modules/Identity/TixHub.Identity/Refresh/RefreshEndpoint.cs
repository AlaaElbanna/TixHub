using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TixHub.BuildingBlocks.Http;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Refresh;

internal sealed record RefreshResponse(string AccessToken, DateTimeOffset ExpiresAt);

internal static class RefreshEndpoint
{
    public static void Map(IEndpointRouteBuilder auth) =>
        auth.MapPost("/refresh", async (HttpContext http, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new RefreshCommand(http.Request.Cookies[RefreshCookie.Name]), ct);
            if (!result.IsSuccess)
            {
                RefreshCookie.Clear(http.Response);
                return result.ToProblem();
            }

            var tokens = result.Value;
            RefreshCookie.Set(http.Response, tokens.RefreshToken, tokens.RefreshTokenExpiresAt);
            return Results.Ok(new RefreshResponse(tokens.AccessToken, tokens.AccessTokenExpiresAt));
        })
        .AllowAnonymous()
        .WithName("Refresh");
}
