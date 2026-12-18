using System.Security.Claims;

namespace TixHub.Catalog.CancelEvent;

internal static class CancelEventEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPost("/{eventId:guid}/cancel", async (Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new CancelEventCommand(user.UserId(), eventId), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("CancelEvent");
}
