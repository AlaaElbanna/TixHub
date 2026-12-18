using System.Text.Json;
using TixHub.BuildingBlocks.Diagnostics;

namespace TixHub.Ticketing.Refunds;

internal sealed record CancelOrderCommand(Guid CustomerId, Guid OrderId) : IRequest<Result<CancelOutcome>>;

internal sealed record CancelOutcome(Guid OrderId, string Status, decimal RefundAmount, string RefundStatus);

/// <summary>
/// A customer cancels a confirmed order up to 48 hours before the event and gets 90% back (F8, BR-5).
/// The order, its tickets, its seats and the refund record change in one transaction.
/// </summary>
internal sealed class CancelOrderHandler(
    TicketingDb db, ICatalogEvents events, ICatalogSales catalog, RefundService refunds,
    TixHub.Ticketing.Waitlist.WaitlistService waitlist, TimeProvider time)
    : IRequestHandler<CancelOrderCommand, Result<CancelOutcome>>
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(48);

    public async Task<Result<CancelOutcome>> Handle(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await db.Orders.SingleOrDefaultAsync(
            o => o.Id == command.OrderId && o.CustomerId == command.CustomerId, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("Order not found");
        }

        if (order.Status != OrderStatus.Confirmed)
        {
            return StateInvalid(order.Status);
        }

        var brief = await events.GetAsync(order.EventId, cancellationToken);
        if (brief is null)
        {
            return Error.NotFound("Event not found");
        }

        // The deadline follows the event's start now, which the organizer may have moved.
        var now = time.GetUtcNow();
        var deadline = brief.StartsAt - Window;
        if (now > deadline)
        {
            return Error.Conflict("cancellation_window_closed",
                $"Orders can be cancelled until {deadline.UtcDateTime:yyyy-MM-dd HH:mm} UTC, 48 hours before the event",
                new { deadline });
        }

        var charge = await db.Checkouts.AsNoTracking()
            .Where(c => c.OrderId == order.Id && c.Step == CheckoutStep.Completed)
            .Select(c => c.Id)
            .SingleAsync(cancellationToken);
        var amount = Refund.CustomerShare(order.Total);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            CancellationStaging.Stage(db, order, charge, RefundReason.CustomerCancelled, amount, now);
            await db.Tickets.Where(t => t.OrderId == order.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now), cancellationToken);
            await db.SeatClaims.Where(c => c.OrderId == order.Id).ExecuteDeleteAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception e) when (TicketingDb.IsConflict(e))
        {
            // Another request cancelled it first. Only one refund exists.
            return StateInvalid(OrderStatus.Cancelled);
        }

        // The seats are for sale again.
        await catalog.SetSoldOutAsync(order.EventId, false, cancellationToken);
        await waitlist.OfferAsync(order.EventId, cancellationToken);

        // Waits for the gateway for a short time; the job continues if it is slow.
        var refundId = await db.Refunds.AsNoTracking().Where(r => r.OrderId == order.Id).Select(r => r.Id).SingleAsync(cancellationToken);
        var after = await refunds.AdvanceAsync(refundId, cancellationToken);
        return new CancelOutcome(order.Id, OrderStatus.Cancelled.ToString(), after.Amount, after.Status.ToString());
    }

    private static Error StateInvalid(OrderStatus state) =>
        Error.Conflict("order_state_invalid", "This order cannot be cancelled", new { state = state.ToString() });
}
