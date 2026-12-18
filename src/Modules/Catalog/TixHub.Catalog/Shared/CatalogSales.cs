using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;
using TixHub.Catalog.Contracts;

namespace TixHub.Catalog.Shared;

internal sealed class CatalogSales(CatalogDb db, TimeProvider time, HybridCache cache, IOptions<CatalogOptions> options)
    : ICatalogSales
{
    public Task<SaleInfo?> GetSaleAsync(Guid eventId, IReadOnlyCollection<Guid> seatIds, CancellationToken cancellationToken) =>
        LoadAsync(eventId, seatIds, cancellationToken);

    public Task<SaleInfo?> GetAllSeatsAsync(Guid eventId, CancellationToken cancellationToken) =>
        LoadAsync(eventId, null, cancellationToken);

    private async Task<SaleInfo?> LoadAsync(Guid eventId, IReadOnlyCollection<Guid>? seatIds, CancellationToken cancellationToken)
    {
        var e = await db.Events.AsNoTracking()
            .Include(x => x.Categories)
            .SingleOrDefaultAsync(
                x => x.Id == eventId && x.State != EventState.Draft && x.State != EventState.Cancelled,
                cancellationToken);
        if (e is null)
        {
            return null;
        }

        var seats = await db.Seats.AsNoTracking()
            .Where(s => s.VenueId == e.VenueId && (seatIds == null || seatIds.Contains(s.Id)))
            .ToListAsync(cancellationToken);
        var seatCount = await db.Seats.CountAsync(s => s.VenueId == e.VenueId, cancellationToken);

        var now = time.GetUtcNow();
        var open = e.State is EventState.Published or EventState.OnSale or EventState.SoldOut
            && e.SalesOpenAt <= now && now < e.StartsAt;
        var earlyBird = e.EarlyBirdEndsAt > now;
        var categoryOfRow = e.Categories
            .SelectMany(c => c.Rows.Select(r => (r.Key, Category: c)))
            .ToDictionary(x => x.Key, x => x.Category, RowKey.Comparer);

        var priced = new List<SaleSeat>();
        foreach (var seat in seats)
        {
            if (categoryOfRow.TryGetValue(new RowKey(seat.Section, seat.Row), out var category))
            {
                var price = earlyBird ? category.EarlyBirdPrice ?? category.Price : category.Price;
                priced.Add(new SaleSeat(seat.Id, seat.Section, seat.Row, seat.Number, price, category.Id, category.Name));
            }
        }

        return new SaleInfo(e.Id, e.Title, e.StartsAt, open, seatCount, options.Value.Currency, priced);
    }

    public async Task SetSoldOutAsync(Guid eventId, bool soldOut, CancellationToken cancellationToken)
    {
        var e = await db.Events.SingleOrDefaultAsync(x => x.Id == eventId, cancellationToken);
        if (e is null || !e.SetSoldOut(soldOut, time.GetUtcNow()))
        {
            return;
        }

        // A lost race is corrected by the next reservation or release.
        if (await db.TrySaveAsync(cancellationToken))
        {
            await cache.RemoveEventAsync(eventId);
        }
    }
}
