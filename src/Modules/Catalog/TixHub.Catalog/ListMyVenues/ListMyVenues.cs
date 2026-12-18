namespace TixHub.Catalog.ListMyVenues;

internal sealed record ListMyVenuesQuery(Guid OrganizerId) : IRequest<Result<ListMyVenuesResponse>>;

internal sealed record ListMyVenuesResponse(IReadOnlyList<VenueSummary> Venues);

internal sealed record VenueSummary(Guid Id, string Name, string City, int Capacity, int SeatCount);

internal sealed class ListMyVenuesHandler(CatalogDb db) : IRequestHandler<ListMyVenuesQuery, Result<ListMyVenuesResponse>>
{
    public async Task<Result<ListMyVenuesResponse>> Handle(ListMyVenuesQuery query, CancellationToken cancellationToken)
    {
        var venues = await db.Venues
            .AsNoTracking()
            .Where(v => v.OrganizerId == query.OrganizerId)
            .OrderBy(v => v.Name)
            .Select(v => new VenueSummary(v.Id, v.Name, v.City, v.Capacity, v.Seats.Count))
            .ToListAsync(cancellationToken);

        return new ListMyVenuesResponse(venues);
    }
}
