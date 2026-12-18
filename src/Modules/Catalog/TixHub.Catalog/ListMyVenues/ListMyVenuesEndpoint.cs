using System.Security.Claims;

namespace TixHub.Catalog.ListMyVenues;

internal static class ListMyVenuesEndpoint
{
    public static void Map(IEndpointRouteBuilder venues) =>
        venues.MapGet("/", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListMyVenuesQuery(user.UserId()), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("ListMyVenues");
}
