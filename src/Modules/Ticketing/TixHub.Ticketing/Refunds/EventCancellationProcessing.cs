using Microsoft.Extensions.Logging;
using TixHub.BuildingBlocks.Diagnostics;
using TixHub.BuildingBlocks.Messaging;

namespace TixHub.Ticketing.Refunds;

/// <summary>Records that an event was cancelled. A repeated message changes nothing.</summary>
internal sealed class EventCancelledHandler(TicketingDb db, TimeProvider time) : IMessageHandler
{
    private sealed record Payload(Guid EventId);

    public string Type => "EventCancelled";

    public async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var payload = System.Text.Json.JsonSerializer.Deserialize<Payload>(message.Payload, System.Text.Json.JsonSerializerOptions.Web)!;
        if (await db.EventCancellations.AnyAsync(c => c.EventId == payload.EventId, cancellationToken))
        {
            return;
        }

        var now = time.GetUtcNow();
        db.EventCancellations.Add(new EventCancellation
        {
            EventId = payload.EventId,
            Status = EventCancellationStatus.Processing,
            CreatedAt = now,
            UpdatedAt = now,
            TraceId = Tracing.CurrentTraceId,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (TicketingDb.IsConflict(e))
        {
            // The same message arrived at the same moment.
        }
    }
}

/// <summary>
/// Works through the orders of a cancelled event in batches (BR-6). It can stop at any moment:
/// what is left is whatever is still confirmed, so the next run continues from there.
/// </summary>
internal sealed class EventCancellationProcessor(TicketingDb db, TimeProvider time, ILogger<EventCancellationProcessor> logger)
{
    private const int Batch = 500;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var started = time.GetUtcNow();
        var events = await db.EventCancellations.AsNoTracking()
            .Where(c => c.Status == EventCancellationStatus.Processing)
            .Select(c => new { c.EventId, c.TraceId })
            .ToListAsync(cancellationToken);

        foreach (var item in events)
        {
            using var trace = Tracing.Continue(item.TraceId, "cancel event orders");
            await db.WaitlistEntries.Where(w => w.EventId == item.EventId
                    && (w.Status == WaitlistStatus.Waiting || w.Status == WaitlistStatus.Offered))
                .ExecuteUpdateAsync(s => s.SetProperty(w => w.Status, WaitlistStatus.Closed), cancellationToken);
            while (await ProcessBatchAsync(item.EventId, cancellationToken))
            {
                if (time.GetUtcNow() - started > TimeSpan.FromSeconds(50))
                {
                    return;
                }
            }

            await FinishIfEmptyAsync(item.EventId, cancellationToken);
        }
    }

    /// <summary>Returns false when there is nothing left to do for the event.</summary>
    private async Task<bool> ProcessBatchAsync(Guid eventId, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            db.ChangeTracker.Clear();
            var now = time.GetUtcNow();
            var orders = await db.Orders
                .Where(o => o.EventId == eventId && o.Status == OrderStatus.Confirmed)
                .OrderBy(o => o.Id)
                .Take(Batch)
                .Include(o => o.Seats)
                .ToListAsync(cancellationToken);

            // Reservations that were not paid are over. Ones being paid finish by themselves and are refunded.
            var unpaid = await db.Orders
                .Where(o => o.EventId == eventId && o.Status == OrderStatus.PendingPayment
                    && !db.Checkouts.Any(c => c.OrderId == o.Id && c.Step != CheckoutStep.Failed))
                .Take(Batch)
                .ToListAsync(cancellationToken);
            if (orders.Count == 0 && unpaid.Count == 0)
            {
                return false;
            }

            var ids = orders.Select(o => o.Id).ToList();
            var charges = await db.Checkouts.AsNoTracking()
                .Where(c => ids.Contains(c.OrderId) && c.Step == CheckoutStep.Completed)
                .ToDictionaryAsync(c => c.OrderId, c => c.Id, cancellationToken);

            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                foreach (var order in orders)
                {
                    CancellationStaging.Stage(db, order, charges[order.Id], RefundReason.EventCancelled, order.Total, now);
                }

                foreach (var order in unpaid)
                {
                    order.Expire();
                }

                var all = ids.Concat(unpaid.Select(o => o.Id)).ToList();
                await db.SaveChangesAsync(cancellationToken);
                await db.Tickets.Where(t => ids.Contains(t.OrderId))
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now), cancellationToken);
                await db.SeatClaims.Where(c => all.Contains(c.OrderId)).ExecuteDeleteAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return true;
            }
            catch (Exception e) when (TicketingDb.IsConflict(e))
            {
                // A customer cancelled one of these orders at the same moment. Look again.
                logger.LogInformation("A batch for event {EventId} met a change in progress and is repeated.", eventId);
            }
        }

        return true;
    }

    private async Task FinishIfEmptyAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var open = await db.Orders.AnyAsync(o => o.EventId == eventId
            && (o.Status == OrderStatus.Confirmed || o.Status == OrderStatus.PendingPayment), cancellationToken);
        if (open)
        {
            return;
        }

        await db.EventCancellations.Where(c => c.EventId == eventId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, EventCancellationStatus.Done)
                .SetProperty(c => c.UpdatedAt, time.GetUtcNow()), cancellationToken);
    }
}
