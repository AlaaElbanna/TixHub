using System.Security.Claims;

namespace TixHub.Catalog.GetVenue;

internal static class GetVenueEndpoint
{
    public static void Map(IEndpointRouteBuilder venues) =>
        venues.MapGet("/{venueId:guid}", async (Guid venueId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetVenueQuery(user.UserId(), venueId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("GetVenue");
}
