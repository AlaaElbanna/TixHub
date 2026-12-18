using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TixHub.Ticketing.Checkouts;

/// <summary>
/// Takes a payment from charging to tickets, or to a refund. Each step is saved, and each can be
/// repeated safely, so a job can continue after a crash (docs/decisions/0009-ticketing.md).
/// </summary>
internal sealed class CheckoutOrchestrator(
    TicketingDb db, IPayments payments, ICatalogSales catalog, ICatalogEvents events, TimeProvider time,
    ILogger<CheckoutOrchestrator> logger)
{
    public async Task<Checkout> AdvanceAsync(Guid checkoutId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var checkout = await db.Checkouts.SingleAsync(c => c.Id == checkoutId, cancellationToken);
        try
        {
            if (checkout.Step == CheckoutStep.Charging)
            {
                await ChargeAsync(checkout, cancellationToken);
            }

            if (checkout.Step == CheckoutStep.Paid)
            {
                await ConfirmAsync(checkout, cancellationToken);
            }

            if (checkout.Step == CheckoutStep.Refunding)
            {
                await RefundAsync(checkout, cancellationToken);
            }
        }
        catch (Exception e) when (TicketingDb.IsConflict(e))
        {
            // The request and the job moved it at once. What was saved first stands.
            logger.LogInformation("Checkout {CheckoutId} was moved by someone else.", checkoutId);
        }

        db.ChangeTracker.Clear();
        return await db.Checkouts.AsNoTracking().SingleAsync(c => c.Id == checkoutId, cancellationToken);
    }

    private async Task ChargeAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == checkout.OrderId, cancellationToken);
        var result = await payments.ChargeAsync(
            checkout.Id, order.Id, order.CustomerId, order.Total, order.Currency, cancellationToken);
        if (result.Status == PaymentStatus.Pending)
        {
            return;
        }

        checkout.Step = result.Status == PaymentStatus.Succeeded ? CheckoutStep.Paid : CheckoutStep.Failed;
        checkout.Reason = result.Reason;
        checkout.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>The order, its seats, its tickets and the message are saved together or not at all.</summary>
    private async Task ConfirmAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var order = await db.Orders.SingleAsync(o => o.Id == checkout.OrderId, cancellationToken);

        // Paid, but the organizer cancelled the event meanwhile: the customer is refunded in full.
        if ((await events.GetAsync(order.EventId, cancellationToken))?.Cancelled == true)
        {
            checkout.Step = CheckoutStep.Refunding;
            checkout.Reason = "The event was cancelled. You are refunded in full.";
            checkout.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var claims = await db.SeatClaims.Where(c => c.OrderId == order.Id).ToListAsync(cancellationToken);

        // Seats lost because the reservation ended: take back the ones that are still free.
        var missing = order.Seats.Select(s => s.SeatId).Except(claims.Select(c => c.SeatId)).Order().ToList();
        if (missing.Count > 0)
        {
            await db.SeatClaims
                .Where(c => c.EventId == order.EventId && c.ExpiresAt <= now
                    && (missing.Contains(c.SeatId) || c.CustomerId == order.CustomerId) && c.OrderId != order.Id)
                .ExecuteDeleteAsync(cancellationToken);
            var others = await db.SeatClaims.AsNoTracking()
                .Where(c => c.EventId == order.EventId
                    && (missing.Contains(c.SeatId) || c.CustomerId == order.CustomerId))
                .ToListAsync(cancellationToken);
            var free = Enumerable.Range(1, Limits.SeatsPerCustomer)
                .Except(others.Where(c => c.CustomerId == order.CustomerId).Select(c => c.Slot)
                    .Concat(claims.Select(c => c.Slot)))
                .ToList();

            if (others.Any(c => missing.Contains(c.SeatId) && c.OrderId != order.Id) || free.Count < missing.Count)
            {
                checkout.Step = CheckoutStep.Refunding;
                checkout.Reason = "The reservation ended and the seats are no longer available. You are refunded in full.";
                checkout.UpdatedAt = now;
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            var added = missing.Select((seatId, i) => new SeatClaim
            {
                EventId = order.EventId,
                SeatId = seatId,
                OrderId = order.Id,
                CustomerId = order.CustomerId,
                Slot = free[i],
            }).ToList();
            db.SeatClaims.AddRange(added);
        }

        foreach (var claim in claims)
        {
            claim.ExpiresAt = null;
        }

        if (order.Confirm(now))
        {
            db.Tickets.AddRange(order.Seats.Select(s => new Ticket(order, s, now)));
            db.Outbox.Add(new OutboxMessage
            {
                Id = Guid.CreateVersion7(),
                Type = "OrderConfirmed",
                Payload = JsonSerializer.Serialize(new
                {
                    orderId = order.Id, customerId = order.CustomerId, eventId = order.EventId, confirmedAt = now,
                    lines = order.Seats.Select(s => new { categoryId = s.CategoryId, price = s.Price }),
                }),
                OccurredAt = now,
                TraceId = TixHub.BuildingBlocks.Diagnostics.Tracing.CurrentTraceId,
            });
        }

        checkout.Step = CheckoutStep.Completed;
        checkout.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task RefundAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == checkout.OrderId, cancellationToken);
        var result = await payments.RefundAsync(checkout.RefundRequestId, checkout.Id, order.Total, cancellationToken);
        if (result.Status == PaymentStatus.Pending)
        {
            return;
        }

        if (result.Status == PaymentStatus.Failed)
        {
            // A failed refund is repeated as a new request until it succeeds.
            checkout.RefundRequestId = Guid.CreateVersion7();
        }
        else
        {
            checkout.Step = CheckoutStep.Refunded;
            order.Expire();
            await db.SeatClaims.Where(c => c.OrderId == order.Id).ExecuteDeleteAsync(cancellationToken);
        }

        checkout.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(CancellationToken.None);
        if (checkout.Step == CheckoutStep.Refunded)
        {
            await catalog.SetSoldOutAsync(order.EventId, false, cancellationToken);
        }
    }
}
