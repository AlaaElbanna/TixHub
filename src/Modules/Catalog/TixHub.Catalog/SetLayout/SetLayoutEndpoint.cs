using System.Security.Claims;

namespace TixHub.Catalog.SetLayout;

internal sealed record SetLayoutRequest(int Version, IReadOnlyList<SectionSpec> Sections);

internal static class SetLayoutEndpoint
{
    public static void Map(IEndpointRouteBuilder venues) =>
        venues.MapPut("/{venueId:guid}/layout", async (
            Guid venueId, SetLayoutRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(
                new SetLayoutCommand(user.UserId(), venueId, request.Version, request.Sections), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("SetVenueLayout");
}
