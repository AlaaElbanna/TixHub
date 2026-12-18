namespace TixHub.Catalog.GetVenue;

internal sealed record GetVenueQuery(Guid OrganizerId, Guid VenueId) : IRequest<Result<VenueResponse>>;

internal sealed record VenueResponse(
    Guid Id, string Name, string Address, string City, int Capacity, int LayoutVersion,
    IReadOnlyList<SectionResponse> Sections);

internal sealed record SectionResponse(string Name, IReadOnlyList<RowResponse> Rows);

internal sealed record RowResponse(string Name, int Seats);

internal sealed class GetVenueHandler(CatalogDb db) : IRequestHandler<GetVenueQuery, Result<VenueResponse>>
{
    public async Task<Result<VenueResponse>> Handle(GetVenueQuery query, CancellationToken cancellationToken)
    {
        var venue = await db.Venues
            .AsNoTracking()
            .Where(v => v.Id == query.VenueId && v.OrganizerId == query.OrganizerId)
            .Select(v => new { v.Id, v.Name, v.Address, v.City, v.Capacity, v.LayoutVersion })
            .SingleOrDefaultAsync(cancellationToken);
        if (venue is null)
        {
            return CatalogErrors.VenueNotFound;
        }

        var rows = await db.Seats
            .AsNoTracking()
            .Where(s => s.VenueId == venue.Id)
            .GroupBy(s => new { s.Section, s.Row })
            .Select(g => new { g.Key.Section, g.Key.Row, Seats = g.Count() })
            .ToListAsync(cancellationToken);

        var sections = rows
            .GroupBy(r => r.Section)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SectionResponse(g.Key, g
                .OrderBy(r => r.Row.Length).ThenBy(r => r.Row, StringComparer.OrdinalIgnoreCase)
                .Select(r => new RowResponse(r.Row, r.Seats))
                .ToList()))
            .ToList();

        return new VenueResponse(
            venue.Id, venue.Name, venue.Address, venue.City, venue.Capacity, venue.LayoutVersion, sections);
    }
}
