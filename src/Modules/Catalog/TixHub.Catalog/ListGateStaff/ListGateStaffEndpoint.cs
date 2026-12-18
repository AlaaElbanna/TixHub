using System.Security.Claims;

namespace TixHub.Catalog.ListGateStaff;

internal static class ListGateStaffEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapGet("/{eventId:guid}/gate-staff", async (
            Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListGateStaffQuery(user.UserId(), eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("ListGateStaff");
}
