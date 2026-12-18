namespace TixHub.Catalog.GetSeatMap;

internal static class GetSeatMapEndpoint
{
    public static void Map(IEndpointRouteBuilder browse) =>
        browse.MapGet("/{eventId:guid}/seat-map", async (Guid eventId, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetSeatMapQuery(eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("GetSeatMap");
}
