namespace TixHub.Ticketing.Checkouts;

internal sealed record PayOrderCommand(Guid CustomerId, Guid OrderId) : IRequest<Result<PaymentOutcome>>;

internal sealed record PaymentOutcome(string Status, string? Reason);

/// <summary>Starts a payment, or continues the one in progress (US-6.1, US-6.2).</summary>
internal sealed class PayOrderHandler(TicketingDb db, CheckoutOrchestrator orchestrator, ICatalogEvents events, TimeProvider time)
    : IRequestHandler<PayOrderCommand, Result<PaymentOutcome>>
{
    public async Task<Result<PaymentOutcome>> Handle(PayOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(
            o => o.Id == command.OrderId && o.CustomerId == command.CustomerId, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("Order not found");
        }

        // From the moment of cancellation no purchase is accepted (F9).
        if ((await events.GetAsync(order.EventId, cancellationToken))?.Cancelled == true)
        {
            return Error.Conflict("event_cancelled", "This event was cancelled");
        }

        var current = await db.Checkouts.AsNoTracking().SingleOrDefaultAsync(
            c => c.OrderId == order.Id && c.Step != CheckoutStep.Failed, cancellationToken);
        if (current is null)
        {
            if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= time.GetUtcNow())
            {
                return Error.Conflict("reservation_expired", "The reservation has ended");
            }

            current = new Checkout
            {
                Id = Guid.CreateVersion7(),
                OrderId = order.Id,
                CustomerId = order.CustomerId,
                RefundRequestId = Guid.CreateVersion7(),
                Step = CheckoutStep.Charging,
                TraceId = TixHub.BuildingBlocks.Diagnostics.Tracing.CurrentTraceId,
                UpdatedAt = time.GetUtcNow(),
            };
            db.Checkouts.Add(current);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException e) when (TicketingDb.IsConflict(e))
            {
                // A second click: the first one is paying.
                return new PaymentOutcome(CheckoutStep.Charging.ToString(), null);
            }
        }

        var after = await orchestrator.AdvanceAsync(current.Id, cancellationToken);
        return after.Step == CheckoutStep.Failed
            ? Error.Conflict("payment_failed", after.Reason ?? "The payment failed")
            : new PaymentOutcome(after.Step.ToString(), after.Reason);
    }
}
