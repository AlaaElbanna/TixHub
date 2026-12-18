using System.Security.Claims;

namespace TixHub.Catalog.GetMyEvent;

internal static class GetMyEventEndpoint
{
    public static void Map(IEndpointRouteBuilder mine) =>
        mine.MapGet("/events/{eventId:guid}", async (Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetMyEventQuery(user.UserId(), eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("GetMyEvent");
}
