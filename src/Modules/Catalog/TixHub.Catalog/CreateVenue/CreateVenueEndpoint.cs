using System.Security.Claims;

namespace TixHub.Catalog.CreateVenue;

internal sealed record CreateVenueRequest(string Name, string Address, string City, int Capacity);

internal static class CreateVenueEndpoint
{
    public static void Map(IEndpointRouteBuilder venues) =>
        venues.MapPost("/", async (CreateVenueRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new CreateVenueCommand(
                user.UserId(), request.Name, request.Address, request.City, request.Capacity), ct);
            return result.IsSuccess
                ? Results.Created($"/api/venues/{result.Value.VenueId}", result.Value)
                : result.ToProblem();
        })
        .WithName("CreateVenue");
}
