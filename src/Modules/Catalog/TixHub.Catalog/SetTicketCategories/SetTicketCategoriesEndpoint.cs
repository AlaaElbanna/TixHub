using System.Security.Claims;

namespace TixHub.Catalog.SetTicketCategories;

internal sealed record SetTicketCategoriesRequest(
    DateTimeOffset? EarlyBirdEndsAt, IReadOnlyList<CategoryInput> Categories);

internal static class SetTicketCategoriesEndpoint
{
    public static void Map(IEndpointRouteBuilder events) =>
        events.MapPut("/{eventId:guid}/ticket-categories", async (
            Guid eventId, SetTicketCategoriesRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new SetTicketCategoriesCommand(
                user.UserId(), eventId, request.EarlyBirdEndsAt, request.Categories), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("SetTicketCategories");
}
