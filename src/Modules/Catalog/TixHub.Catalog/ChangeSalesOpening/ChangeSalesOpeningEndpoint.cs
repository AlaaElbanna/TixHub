using System.Security.Claims;

namespace TixHub.Catalog.ChangeSalesOpening;

internal sealed record ChangeSalesOpeningRequest(DateTimeOffset SalesOpenAt);

internal static class ChangeSalesOpeningEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPut("/{eventId:guid}/sales-opening", async (Guid eventId, ChangeSalesOpeningRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ChangeSalesOpeningCommand(user.UserId(), eventId, request.SalesOpenAt), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("ChangeSalesOpening");
}
