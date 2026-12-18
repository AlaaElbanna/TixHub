using System.Text.Json;
using Microsoft.Extensions.Logging;
using TixHub.BuildingBlocks.Diagnostics;

namespace TixHub.Ticketing.Waitlist;

/// <summary>
/// Offers freed seats to the customers waiting for them, in the order they joined (BR-8).
/// An offer is a reservation of its own that lasts 15 minutes, so the seats are held by the same
/// database rule as any other reservation. Safe to run at any moment and from several places at once.
/// </summary>
internal sealed class WaitlistService(
    TicketingDb db, ICatalogSales catalog, TimeProvider time, ILogger<WaitlistService> logger)
{
    private const int Batch = 500;

    public async Task OfferAsync(Guid eventId, CancellationToken cancellationToken)
    {
        await ReconcileAsync(eventId, cancellationToken);

        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                await TryOfferAsync(eventId, cancellationToken);
                break;
            }
            catch (Exception e) when (TicketingDb.IsConflict(e))
            {
                // Another request took a seat or moved an entry at the same moment. Look again.
                logger.LogInformation("Waitlist offers for event {EventId} met a change in progress.", eventId);
            }
        }

        // Offers take seats back, so the event may be sold out again.
        db.ChangeTracker.Clear();
        var sale = await catalog.GetAllSeatsAsync(eventId, cancellationToken);
        if (sale is not null)
        {
            var now = time.GetUtcNow();
            var held = await db.SeatClaims.CountAsync(c => c.EventId == eventId && (c.ExpiresAt == null || c.ExpiresAt > now), cancellationToken);
            await catalog.SetSoldOutAsync(eventId, held >= sale.SeatCount, cancellationToken);
        }
    }

    /// <summary>Settles the entries whose offer was paid for or has ended.</summary>
    public async Task ReconcileAsync(Guid eventId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var offered = await db.WaitlistEntries
            .Where(e => e.EventId == eventId && e.Status == WaitlistStatus.Offered)
            .ToListAsync(cancellationToken);
        if (offered.Count == 0)
        {
            return;
        }

        var ids = offered.Select(e => e.OfferOrderId!.Value).ToList();
        var now = time.GetUtcNow();
        var orders = await db.Orders.AsNoTracking().Where(o => ids.Contains(o.Id))
            .Select(o => new
            {
                o.Id, o.Status, o.ExpiresAt, Count = o.Seats.Count,
                Paying = db.Checkouts.Any(c => c.OrderId == o.Id && c.Step != CheckoutStep.Failed),
            })
            .ToDictionaryAsync(o => o.Id, cancellationToken);

        foreach (var entry in offered)
        {
            var order = orders[entry.OfferOrderId!.Value];
            if (order.Status == OrderStatus.Confirmed)
            {
                var remaining = entry.Seats - order.Count;
                // A partly bought offer keeps the place in line for the seats still wanted.
                entry.Status = remaining > 0 ? WaitlistStatus.Waiting : WaitlistStatus.Fulfilled;
                if (remaining > 0)
                {
                    entry.Seats = remaining;
                }

                entry.OfferOrderId = null;
            }
            else if (order.Status == OrderStatus.PendingPayment && (order.ExpiresAt > now || order.Paying))
            {
                continue;
            }
            else
            {
                entry.Status = WaitlistStatus.Expired;
            }

            entry.UpdatedAt = now;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception e) when (TicketingDb.IsConflict(e))
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task TryOfferAsync(Guid eventId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var waiting = await db.WaitlistEntries
            .Where(e => e.EventId == eventId && e.Status == WaitlistStatus.Waiting)
            .OrderBy(e => e.JoinedAt).ThenBy(e => e.Id)
            .Take(Batch)
            .ToListAsync(cancellationToken);
        if (waiting.Count == 0)
        {
            return;
        }

        var sale = await catalog.GetAllSeatsAsync(eventId, cancellationToken);
        if (sale is not { SalesOpen: true })
        {
            return;
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SeatClaims.Where(c => c.EventId == eventId && c.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);

        var claimed = await db.SeatClaims.AsNoTracking().Where(c => c.EventId == eventId)
            .Select(c => new { c.SeatId, c.CustomerId, c.Slot }).ToListAsync(cancellationToken);
        var taken = claimed.Select(c => c.SeatId).ToHashSet();
        var free = sale.Seats.Where(s => !taken.Contains(s.SeatId))
            .OrderBy(s => s.Section).ThenBy(s => s.Row).ThenBy(s => s.Number).ToList();
        var slotsUsed = claimed.GroupBy(c => c.CustomerId).ToDictionary(g => g.Key, g => g.Select(c => c.Slot).ToHashSet());

        foreach (var entry in waiting)
        {
            if (free.Count == 0)
            {
                break;
            }

            var freeSlots = Enumerable.Range(1, Limits.SeatsPerCustomer)
                .Except(slotsUsed.GetValueOrDefault(entry.CustomerId) ?? []).ToList();
            var possible = Math.Min(free.Count, freeSlots.Count);

            // Whoever cannot be served now keeps their place and the next in line is looked at (BR-8).
            int give;
            if (possible >= entry.Seats)
            {
                give = entry.Seats;
            }
            else if (entry.AcceptFewer && possible > 0)
            {
                give = possible;
            }
            else
            {
                continue;
            }

            var chosen = BestBlock(free, give);
            free.RemoveAll(s => chosen.Contains(s));
            var order = new Order(entry.CustomerId, sale with { Seats = chosen }, now, TimeSpan.FromMinutes(WaitlistEntry.OfferMinutes));
            db.Orders.Add(order);
            // In seat order, like every reservation, so overlapping requests do not deadlock.
            db.SeatClaims.AddRange(chosen.OrderBy(s => s.SeatId).Select((s, i) => new SeatClaim
            {
                EventId = eventId, SeatId = s.SeatId, OrderId = order.Id, CustomerId = entry.CustomerId,
                Slot = freeSlots[i], ExpiresAt = order.ExpiresAt,
            }));
            entry.Status = WaitlistStatus.Offered;
            entry.OfferOrderId = order.Id;
            entry.UpdatedAt = now;
            db.Outbox.Add(new OutboxMessage
            {
                Id = Guid.CreateVersion7(),
                Type = "WaitlistOffered",
                Payload = JsonSerializer.Serialize(new
                {
                    orderId = order.Id, customerId = entry.CustomerId, eventId, seats = chosen.Count,
                    wanted = entry.Seats, expiresAt = order.ExpiresAt,
                }),
                OccurredAt = now,
                TraceId = Tracing.CurrentTraceId,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The seats together in one row if there are enough of them, otherwise the first free ones.</summary>
    private static List<SaleSeat> BestBlock(List<SaleSeat> free, int count)
    {
        foreach (var row in free.GroupBy(s => (s.Section, s.Row)))
        {
            var run = new List<SaleSeat>();
            foreach (var seat in row.OrderBy(s => s.Number))
            {
                if (run.Count > 0 && seat.Number != run[^1].Number + 1)
                {
                    run.Clear();
                }

                run.Add(seat);
                if (run.Count == count)
                {
                    return run;
                }
            }
        }

        return free.Take(count).ToList();
    }
}
