using System.Security.Claims;

namespace TixHub.Catalog.ListMyEvents;

internal static class ListMyEventsEndpoint
{
    public static void Map(IEndpointRouteBuilder mine) =>
        mine.MapGet("/events", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListMyEventsQuery(user.UserId()), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("ListMyEvents");
}
