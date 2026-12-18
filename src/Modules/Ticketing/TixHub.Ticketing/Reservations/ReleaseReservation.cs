namespace TixHub.Ticketing.Reservations;

internal sealed record ReleaseReservationCommand(Guid CustomerId, Guid OrderId) : IRequest<Result>;

/// <summary>A customer gives the seats back before the reservation ends (US-5.3).</summary>
internal sealed class ReleaseReservationHandler(TicketingDb db, ICatalogSales catalog, TixHub.Ticketing.Waitlist.WaitlistService waitlist)
    : IRequestHandler<ReleaseReservationCommand, Result>
{
    public async Task<Result> Handle(ReleaseReservationCommand command, CancellationToken cancellationToken)
    {
        var order = await db.Orders.SingleOrDefaultAsync(
            o => o.Id == command.OrderId && o.CustomerId == command.CustomerId, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("Reservation not found");
        }

        var paying = await db.Checkouts.AnyAsync(
            c => c.OrderId == order.Id && c.Step != CheckoutStep.Failed, cancellationToken);
        if (order.Status != OrderStatus.PendingPayment || paying)
        {
            return Error.Conflict("order_state_invalid", "This reservation can no longer be released",
                new { state = order.Status.ToString() });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        order.Expire();
        await db.SaveChangesAsync(cancellationToken);
        await db.SeatClaims.Where(c => c.OrderId == order.Id).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await catalog.SetSoldOutAsync(order.EventId, false, cancellationToken);
        await waitlist.OfferAsync(order.EventId, cancellationToken);
        return Result.Success();
    }
}
