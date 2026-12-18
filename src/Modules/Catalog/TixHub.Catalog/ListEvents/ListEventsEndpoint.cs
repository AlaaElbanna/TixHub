namespace TixHub.Catalog.ListEvents;

internal static class ListEventsEndpoint
{
    public static void Map(IEndpointRouteBuilder browse) =>
        browse.MapGet("/", async (
            string? city, string? category, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize,
            ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListEventsQuery(city, category, from, to, page ?? 1, pageSize ?? 20), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("ListEvents");
}
