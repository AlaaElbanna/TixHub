using Microsoft.Extensions.Caching.Hybrid;

namespace TixHub.Catalog.Shared;

internal static class OrganizerEvents
{
    /// <summary>
    /// Loads the organizer's own event, applies a change, saves it and drops the cached copy.
    /// Another organizer's event is reported as not found.
    /// </summary>
    public static async Task<Result> ChangeEventAsync(
        this CatalogDb db, HybridCache cache, Guid organizerId, Guid eventId,
        Func<Event, Task<Result>> change, CancellationToken cancellationToken)
    {
        var found = await db.Events
            .Include(e => e.Categories)
            .SingleOrDefaultAsync(e => e.Id == eventId && e.OrganizerId == organizerId, cancellationToken);
        if (found is null)
        {
            return CatalogErrors.EventNotFound;
        }

        var result = await change(found);
        if (!result.IsSuccess)
        {
            return result;
        }

        if (!await db.TrySaveAsync(cancellationToken))
        {
            return CatalogErrors.ChangedMeanwhile;
        }

        await cache.RemoveEventAsync(eventId);
        return Result.Success();
    }

    /// <summary>
    /// The venue's rows. The venue row is marked as changed, so that saving a new layout at the
    /// same moment conflicts instead of slipping past the check.
    /// </summary>
    public static async Task<IReadOnlyList<RowKey>> LockVenueRowsAsync(
        this CatalogDb db, Guid venueId, CancellationToken cancellationToken)
    {
        var venue = await db.Venues.SingleAsync(v => v.Id == venueId, cancellationToken);
        db.Entry(venue).Property(v => v.LayoutVersion).IsModified = true;

        var rows = await db.Seats
            .Where(s => s.VenueId == venueId)
            .Select(s => new { s.Section, s.Row })
            .Distinct()
            .ToListAsync(cancellationToken);
        return rows.Select(r => new RowKey(r.Section, r.Row)).ToList();
    }
}
