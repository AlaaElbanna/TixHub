using System.Security.Claims;

namespace TixHub.Catalog.AssignGateStaff;

internal sealed record AssignGateStaffRequest(string Email);

internal static class AssignGateStaffEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPost("/{eventId:guid}/gate-staff", async (
            Guid eventId, AssignGateStaffRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new AssignGateStaffCommand(user.UserId(), eventId, request.Email), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("AssignGateStaff");
}
