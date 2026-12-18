using System.Security.Claims;

namespace TixHub.Catalog.CreateEvent;

internal sealed record CreateEventRequest(
    Guid VenueId, string Title, string Description, string Category, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

internal static class CreateEventEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPost("/", async (CreateEventRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new CreateEventCommand(
                user.UserId(), request.VenueId, request.Title, request.Description, request.Category,
                request.StartsAt, request.EndsAt), ct);
            return result.IsSuccess
                ? Results.Created($"/api/my/events/{result.Value.EventId}", result.Value)
                : result.ToProblem();
        })
        .WithName("CreateEvent");
}
