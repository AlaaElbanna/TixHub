using Hangfire;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;

namespace TixHub.Catalog.Scheduling;

/// <summary>
/// Runs every minute: opens sales that are due and completes events that have ended
/// (docs/decisions/0008-catalog.md, section 4). Booking never depends on it.
/// </summary>
internal sealed class EventTimesJob(CatalogDb db, TimeProvider time, HybridCache cache, ILogger<EventTimesJob> logger)
{
    public const string Id = "catalog-event-times";

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = await db.Events
            .AsNoTracking()
            .Where(e => (e.State == EventState.Published && e.SalesOpenAt <= now)
                || ((e.State == EventState.Published || e.State == EventState.OnSale || e.State == EventState.SoldOut)
                    && e.EndsAt <= now))
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        foreach (var id in due)
        {
            // One event at a time, so a change made by its organizer at this moment only delays that event.
            db.ChangeTracker.Clear();
            var e = await db.Events.SingleAsync(x => x.Id == id, cancellationToken);
            var changed = e.OpenSales(now);
            changed = e.Complete(now) || changed;
            if (!changed)
            {
                continue;
            }

            if (!await db.TrySaveAsync(cancellationToken))
            {
                logger.LogInformation("Event {EventId} changed while the job ran; it is retried next minute.", id);
                continue;
            }

            await cache.RemoveEventAsync(id);
            logger.LogInformation("Event {EventId} is now {State}.", id, e.State);
        }
    }
}
