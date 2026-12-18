using System.Security.Claims;

namespace TixHub.Catalog.UpdateEvent;

internal sealed record UpdateEventRequest(
    string Title, string Description, string Category, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

internal static class UpdateEventEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPut("/{eventId:guid}", async (
            Guid eventId, UpdateEventRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new UpdateEventCommand(
                user.UserId(), eventId, request.Title, request.Description, request.Category,
                request.StartsAt, request.EndsAt), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("UpdateEvent");
}
