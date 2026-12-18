using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TixHub.Identity.Tokens;

namespace TixHub.Identity.Logout;

internal static class LogoutEndpoint
{
    // Same path as refresh: the browser sends the refresh cookie to that path only.
    public static void Map(IEndpointRouteBuilder auth) =>
        auth.MapDelete("/refresh", async (HttpContext http, ISender sender, CancellationToken ct) =>
        {
            await sender.Send(new LogoutCommand(http.Request.Cookies[RefreshCookie.Name]), ct);
            RefreshCookie.Clear(http.Response);
            return Results.NoContent();
        })
        .AllowAnonymous()
        .WithName("Logout");
}
