namespace TixHub.Catalog.GetEvent;

internal static class GetEventEndpoint
{
    public static void Map(IEndpointRouteBuilder browse) =>
        browse.MapGet("/{eventId:guid}", async (Guid eventId, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetEventQuery(eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("GetEvent");
}
