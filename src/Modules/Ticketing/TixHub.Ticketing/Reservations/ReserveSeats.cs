namespace TixHub.Ticketing.Reservations;

internal sealed record ReserveSeatsCommand(Guid CustomerId, Guid EventId, IReadOnlyList<Guid> SeatIds)
    : IRequest<Result<ReservationResponse>>;

internal sealed record ReservationResponse(
    Guid OrderId, DateTimeOffset ExpiresAt, DateTimeOffset ServerTime, decimal Total, string Currency);

internal sealed class ReserveSeatsValidator : AbstractValidator<ReserveSeatsCommand>
{
    public ReserveSeatsValidator() =>
        RuleFor(c => c.SeatIds).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(ids => ids.Count <= Limits.SeatsPerCustomer).WithMessage("At most 6 seats.")
            .Must(ids => ids.Distinct().Count() == ids.Count).WithMessage("A seat is listed twice.");
}

/// <summary>All the seats or none of them (F5). The database decides who gets a seat.</summary>
internal sealed class ReserveSeatsHandler(TicketingDb db, ICatalogSales catalog, TimeProvider time)
    : IRequestHandler<ReserveSeatsCommand, Result<ReservationResponse>>
{
    private const int Attempts = 5;

    public async Task<Result<ReservationResponse>> Handle(ReserveSeatsCommand command, CancellationToken cancellationToken)
    {
        var sale = await catalog.GetSaleAsync(command.EventId, command.SeatIds, cancellationToken);
        if (sale is null)
        {
            return Error.NotFound("Event not found");
        }

        if (!sale.SalesOpen)
        {
            return Error.Conflict("sales_closed", "Sales are not open for this event");
        }

        if (sale.Seats.Count != command.SeatIds.Count)
        {
            return Error.Validation(new Dictionary<string, string[]> { ["seatIds"] = ["A seat does not belong to this event."] });
        }

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                var result = await TryReserveAsync(command, sale, cancellationToken);
                if (result.IsSuccess)
                {
                    var taken = await db.SeatClaims.CountAsync(c => c.EventId == sale.EventId, cancellationToken);
                    await catalog.SetSoldOutAsync(sale.EventId, taken >= sale.SeatCount, cancellationToken);
                }

                return result;
            }
            catch (Exception e) when (TicketingDb.IsConflict(e))
            {
                // Someone else took a seat or a slot first. Look again: the next pass says which.
            }
        }

        return Error.Conflict("seats_unavailable", "Some seats are not available",
            new { seats = sale.Seats.Select(s => new { seatId = s.SeatId, section = s.Section, row = s.Row, number = s.Number }) });
    }

    private async Task<Result<ReservationResponse>> TryReserveAsync(
        ReserveSeatsCommand command, SaleInfo sale, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // An ended reservation frees its seats and slots at once, whether or not the job has run.
        await db.SeatClaims
            .Where(c => c.EventId == command.EventId && c.ExpiresAt <= now
                && (command.SeatIds.Contains(c.SeatId) || c.CustomerId == command.CustomerId))
            .ExecuteDeleteAsync(cancellationToken);

        var taken = await db.SeatClaims.AsNoTracking()
            .Where(c => c.EventId == command.EventId && command.SeatIds.Contains(c.SeatId))
            .Select(c => c.SeatId)
            .ToListAsync(cancellationToken);
        if (taken.Count > 0)
        {
            return Error.Conflict("seats_unavailable", "Some seats are not available", new
            {
                seats = sale.Seats.Where(s => taken.Contains(s.SeatId))
                    .Select(s => new { seatId = s.SeatId, section = s.Section, row = s.Row, number = s.Number }),
            });
        }

        var used = await db.SeatClaims.AsNoTracking()
            .Where(c => c.EventId == command.EventId && c.CustomerId == command.CustomerId)
            .Select(c => c.Slot)
            .ToListAsync(cancellationToken);
        var free = Enumerable.Range(1, Limits.SeatsPerCustomer).Except(used).ToList();
        if (free.Count < command.SeatIds.Count)
        {
            return Error.Conflict("seat_limit_exceeded", "You can hold at most 6 seats for one event",
                new { remaining = free.Count });
        }

        var order = new Order(command.CustomerId, sale, now);
        db.Orders.Add(order);
        // Always in the same order, so two overlapping requests do not deadlock.
        db.SeatClaims.AddRange(command.SeatIds.Order().Select((seatId, i) => new SeatClaim
        {
            EventId = command.EventId,
            SeatId = seatId,
            OrderId = order.Id,
            CustomerId = command.CustomerId,
            Slot = free[i],
            ExpiresAt = order.ExpiresAt,
        }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new ReservationResponse(order.Id, order.ExpiresAt, now, order.Total, order.Currency);
    }
}
