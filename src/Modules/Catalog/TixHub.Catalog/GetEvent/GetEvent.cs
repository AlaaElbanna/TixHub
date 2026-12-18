using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace TixHub.Catalog.GetEvent;

internal sealed record GetEventQuery(Guid EventId) : IRequest<Result<EventResponse>>;

internal sealed record EventResponse(
    Guid Id, string Title, string Description, string Category, string Venue, string Address, string City,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, string State, DateTimeOffset SalesOpenAt, bool SalesOpen,
    DateTimeOffset ServerTime, string Currency, IReadOnlyList<PriceResponse> Categories);

internal sealed record PriceResponse(
    Guid Id, string Name, decimal CurrentPrice, decimal Price, decimal? EarlyBirdPrice, DateTimeOffset? EarlyBirdEndsAt);

/// <summary>The part of an event that changes rarely and is cached.</summary>
internal sealed record CachedEvent(
    Guid Id, string Title, string Description, string Category, string Venue, string Address, string City,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, EventState State, DateTimeOffset SalesOpenAt,
    DateTimeOffset? EarlyBirdEndsAt, List<CachedPrice> Categories);

internal sealed record CachedPrice(Guid Id, string Name, decimal Price, decimal? EarlyBirdPrice);

/// <summary>Details, categories and current prices of an event (US-4.2).</summary>
internal sealed class GetEventHandler(
    CatalogDb db, HybridCache cache, TimeProvider time, IOptions<CatalogOptions> options)
    : IRequestHandler<GetEventQuery, Result<EventResponse>>
{
    public async Task<Result<EventResponse>> Handle(GetEventQuery query, CancellationToken cancellationToken)
    {
        var e = await cache.GetOrCreateAsync(
            $"event-details:{query.EventId}",
            async ct => await LoadAsync(query.EventId, ct),
            CatalogCache.Lifetime,
            [CatalogCache.EventTag(query.EventId)],
            cancellationToken);
        if (e is null)
        {
            return CatalogErrors.EventNotFound;
        }

        // Anything that depends on the time is worked out now, not cached.
        var now = time.GetUtcNow();
        var salesOpen = e.State is EventState.Published or EventState.OnSale && e.SalesOpenAt <= now && now < e.StartsAt;
        var earlyBird = e.EarlyBirdEndsAt > now;

        return new EventResponse(
            e.Id, e.Title, e.Description, e.Category, e.Venue, e.Address, e.City, e.StartsAt, e.EndsAt,
            e.State.ToString(), e.SalesOpenAt, salesOpen, now, options.Value.Currency,
            e.Categories
                .Select(c => new PriceResponse(
                    c.Id, c.Name, earlyBird ? c.EarlyBirdPrice ?? c.Price : c.Price, c.Price, c.EarlyBirdPrice,
                    c.EarlyBirdPrice is null ? null : e.EarlyBirdEndsAt))
                .ToList());
    }

    private async Task<CachedEvent?> LoadAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var found = await db.Events.AsNoTracking()
            .Include(e => e.Categories)
            .Where(e => e.Id == eventId && e.State != EventState.Draft && e.State != EventState.Cancelled)
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var venue = await db.Venues.AsNoTracking()
            .Where(v => v.Id == found.VenueId)
            .Select(v => new { v.Name, v.Address, v.City })
            .SingleAsync(cancellationToken);

        return new CachedEvent(
            found.Id, found.Title, found.Description, found.Category, venue.Name, venue.Address, venue.City,
            found.StartsAt, found.EndsAt, found.State, found.SalesOpenAt!.Value, found.EarlyBirdEndsAt,
            found.Categories.OrderByDescending(c => c.Price)
                .Select(c => new CachedPrice(c.Id, c.Name, c.Price, c.EarlyBirdPrice))
                .ToList());
    }
}
