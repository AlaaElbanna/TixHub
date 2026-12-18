using System.Security.Claims;

namespace TixHub.Catalog.RemoveGateStaff;

internal static class RemoveGateStaffEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapDelete("/{eventId:guid}/gate-staff/{userId:guid}", async (
            Guid eventId, Guid userId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new RemoveGateStaffCommand(user.UserId(), eventId, userId), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("RemoveGateStaff");
}
