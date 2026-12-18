using System.Security.Claims;

namespace TixHub.Catalog.PublishEvent;

internal sealed record PublishEventRequest(DateTimeOffset SalesOpenAt);

internal static class PublishEventEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPost("/{eventId:guid}/publish", async (Guid eventId, PublishEventRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new PublishEventCommand(user.UserId(), eventId, request.SalesOpenAt), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("PublishEvent");
}
