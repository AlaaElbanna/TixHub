namespace TixHub.Catalog.ListMyEvents;

internal sealed record ListMyEventsQuery(Guid OrganizerId) : IRequest<Result<ListMyEventsResponse>>;

internal sealed record ListMyEventsResponse(IReadOnlyList<MyEventSummary> Events);

internal sealed record MyEventSummary(Guid Id, string Title, Guid VenueId, DateTimeOffset StartsAt, string State);

internal sealed class ListMyEventsHandler(CatalogDb db) : IRequestHandler<ListMyEventsQuery, Result<ListMyEventsResponse>>
{
    public async Task<Result<ListMyEventsResponse>> Handle(ListMyEventsQuery query, CancellationToken cancellationToken)
    {
        var events = await db.Events
            .AsNoTracking()
            .Where(e => e.OrganizerId == query.OrganizerId)
            .OrderByDescending(e => e.StartsAt)
            .Select(e => new { e.Id, e.Title, e.VenueId, e.StartsAt, e.State })
            .ToListAsync(cancellationToken);

        return new ListMyEventsResponse(events
            .Select(e => new MyEventSummary(e.Id, e.Title, e.VenueId, e.StartsAt, e.State.ToString()))
            .ToList());
    }
}
