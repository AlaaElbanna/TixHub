namespace TixHub.Catalog.GetMyEvent;

internal sealed record GetMyEventQuery(Guid OrganizerId, Guid EventId) : IRequest<Result<MyEventResponse>>;

internal sealed record MyEventResponse(
    Guid Id, Guid VenueId, string Title, string Description, string Category,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, string State, DateTimeOffset? SalesOpenAt,
    DateTimeOffset? EarlyBirdEndsAt, IReadOnlyList<MyCategory> Categories);

internal sealed record MyCategory(Guid Id, string Name, decimal Price, decimal? EarlyBirdPrice, IReadOnlyList<MyRow> Rows);

internal sealed record MyRow(string Section, string Row);

internal sealed class GetMyEventHandler(CatalogDb db) : IRequestHandler<GetMyEventQuery, Result<MyEventResponse>>
{
    public async Task<Result<MyEventResponse>> Handle(GetMyEventQuery query, CancellationToken cancellationToken)
    {
        var e = await db.Events
            .AsNoTracking()
            .Include(x => x.Categories)
            .SingleOrDefaultAsync(x => x.Id == query.EventId && x.OrganizerId == query.OrganizerId, cancellationToken);
        if (e is null)
        {
            return CatalogErrors.EventNotFound;
        }

        return new MyEventResponse(
            e.Id, e.VenueId, e.Title, e.Description, e.Category, e.StartsAt, e.EndsAt, e.State.ToString(),
            e.SalesOpenAt, e.EarlyBirdEndsAt,
            e.Categories
                .OrderByDescending(c => c.Price)
                .Select(c => new MyCategory(c.Id, c.Name, c.Price, c.EarlyBirdPrice,
                    c.Rows.Select(r => new MyRow(r.Section, r.Row)).ToList()))
                .ToList());
    }
}
