using Microsoft.Extensions.Caching.Hybrid;
using TixHub.Catalog.Contracts;

namespace TixHub.Catalog.GetSeatMap;

internal sealed record GetSeatMapQuery(Guid EventId) : IRequest<Result<SeatMapResponse>>;

internal sealed record SeatMapResponse(Guid EventId, List<MapSection> Sections);

internal sealed record MapSection(string Name, List<MapRow> Rows);

internal sealed record MapRow(string Name, Guid? CategoryId, List<MapSeat> Seats);

/// <summary>A seat is unavailable while it is reserved or sold.</summary>
internal sealed record MapSeat(Guid Id, int Number, bool Available);

/// <summary>The seat map of an event (US-4.3).</summary>
internal sealed class GetSeatMapHandler(CatalogDb db, HybridCache cache, ISeatAvailability availability)
    : IRequestHandler<GetSeatMapQuery, Result<SeatMapResponse>>
{
    public async Task<Result<SeatMapResponse>> Handle(GetSeatMapQuery query, CancellationToken cancellationToken)
    {
        // The venue of an event never changes, so this lookup is cached too: it gives the venue tag.
        var venueId = await cache.GetOrCreateAsync(
            $"event-venue:{query.EventId}",
            async ct => await db.Events.AsNoTracking()
                .Where(e => e.Id == query.EventId && e.State != EventState.Draft && e.State != EventState.Cancelled)
                .Select(e => (Guid?)e.VenueId)
                .SingleOrDefaultAsync(ct),
            CatalogCache.Lifetime,
            [CatalogCache.EventTag(query.EventId)],
            cancellationToken);
        if (venueId is not { } venue)
        {
            return CatalogErrors.EventNotFound;
        }

        var layout = await cache.GetOrCreateAsync(
            $"seat-map:{query.EventId}",
            async ct => await LoadAsync(query.EventId, venue, ct),
            CatalogCache.Lifetime,
            [CatalogCache.EventTag(query.EventId), CatalogCache.VenueTag(venue)],
            cancellationToken);

        // Seat status is cached for a few seconds only (NFR-3).
        var taken = await cache.GetOrCreateAsync(
            $"taken-seats:{query.EventId}",
            async ct => (await availability.TakenSeatsAsync(query.EventId, ct)).ToHashSet(),
            new HybridCacheEntryOptions { Expiration = TimeSpan.FromSeconds(4) },
            [CatalogCache.EventTag(query.EventId)],
            cancellationToken);

        return layout with
        {
            Sections = layout.Sections
                .Select(s => s with
                {
                    Rows = s.Rows
                        .Select(r => r with
                        {
                            Seats = r.Seats.Select(x => x with { Available = !taken.Contains(x.Id) }).ToList(),
                        })
                        .ToList(),
                })
                .ToList(),
        };
    }

    private async Task<SeatMapResponse> LoadAsync(Guid eventId, Guid venueId, CancellationToken cancellationToken)
    {
        var categories = await db.Events.AsNoTracking()
            .Where(e => e.Id == eventId)
            .SelectMany(e => e.Categories)
            .ToListAsync(cancellationToken);
        var categoryOfRow = categories
            .SelectMany(c => c.Rows.Select(r => (r.Key, c.Id)))
            .ToDictionary(x => x.Key, x => (Guid?)x.Id, RowKey.Comparer);

        var seats = await db.Seats.AsNoTracking()
            .Where(s => s.VenueId == venueId)
            .Select(s => new { s.Id, s.Section, s.Row, s.Number })
            .ToListAsync(cancellationToken);

        var sections = seats
            .GroupBy(s => s.Section)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(section => new MapSection(section.Key, section
                .GroupBy(s => s.Row)
                .OrderBy(g => g.Key.Length).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(row => new MapRow(
                    row.Key,
                    categoryOfRow.GetValueOrDefault(new RowKey(section.Key, row.Key)),
                    row.OrderBy(s => s.Number).Select(s => new MapSeat(s.Id, s.Number, true)).ToList()))
                .ToList()))
            .ToList();

        return new SeatMapResponse(eventId, sections);
    }
}
