namespace TixHub.Ticketing.Waitlist;

internal sealed record JoinWaitlistCommand(Guid CustomerId, Guid EventId, int Seats, bool AcceptFewer)
    : IRequest<Result<WaitlistResponse>>;

internal sealed record LeaveWaitlistCommand(Guid CustomerId, Guid EventId) : IRequest<Result>;

internal sealed record GetWaitlistQuery(Guid CustomerId, Guid EventId) : IRequest<Result<WaitlistResponse>>;

internal sealed record WaitlistResponse(
    string Status, int Seats, bool AcceptFewer, int? Position, Guid? OfferOrderId, DateTimeOffset? OfferExpiresAt);

internal sealed class JoinWaitlistValidator : AbstractValidator<JoinWaitlistCommand>
{
    public JoinWaitlistValidator() =>
        RuleFor(c => c.Seats).InclusiveBetween(1, Limits.SeatsPerCustomer).WithMessage("Between 1 and 6 seats.");
}

/// <summary>Joining, leaving and following a place on the waitlist (US-10.1, US-10.3).</summary>
internal sealed class WaitlistHandlers(
    TicketingDb db, ICatalogSales catalog, WaitlistService waitlist, TimeProvider time) :
    IRequestHandler<JoinWaitlistCommand, Result<WaitlistResponse>>,
    IRequestHandler<LeaveWaitlistCommand, Result>,
    IRequestHandler<GetWaitlistQuery, Result<WaitlistResponse>>
{
    public async Task<Result<WaitlistResponse>> Handle(JoinWaitlistCommand command, CancellationToken cancellationToken)
    {
        var sale = await catalog.GetAllSeatsAsync(command.EventId, cancellationToken);
        if (sale is null)
        {
            return Error.NotFound("Event not found");
        }

        if (!sale.SalesOpen)
        {
            return Error.Conflict("sales_closed", "Sales are not open for this event");
        }

        var now = time.GetUtcNow();
        var held = await db.SeatClaims.AsNoTracking()
            .Where(c => c.EventId == command.EventId && (c.ExpiresAt == null || c.ExpiresAt > now))
            .Select(c => c.CustomerId).ToListAsync(cancellationToken);
        if (held.Count < sale.SeatCount)
        {
            return Error.Conflict("event_not_sold_out", "There are still seats available for this event");
        }

        var mine = held.Count(c => c == command.CustomerId);
        if (mine + command.Seats > Limits.SeatsPerCustomer)
        {
            return Error.Conflict("seat_limit_exceeded", "You can hold at most 6 seats for one event",
                new { remaining = Limits.SeatsPerCustomer - mine });
        }

        db.WaitlistEntries.Add(new WaitlistEntry
        {
            Id = Guid.CreateVersion7(),
            EventId = command.EventId,
            CustomerId = command.CustomerId,
            Seats = command.Seats,
            AcceptFewer = command.AcceptFewer,
            Status = WaitlistStatus.Waiting,
            JoinedAt = now,
            UpdatedAt = now,
            TraceId = TixHub.BuildingBlocks.Diagnostics.Tracing.CurrentTraceId,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (TicketingDb.IsConflict(e))
        {
            return Error.Conflict("already_on_waitlist", "You are already on the waitlist of this event");
        }

        return await Handle(new GetWaitlistQuery(command.CustomerId, command.EventId), cancellationToken);
    }

    public async Task<Result> Handle(LeaveWaitlistCommand command, CancellationToken cancellationToken)
    {
        await waitlist.ReconcileAsync(command.EventId, cancellationToken);
        var entry = await db.WaitlistEntries.SingleOrDefaultAsync(
            e => e.EventId == command.EventId && e.CustomerId == command.CustomerId
                && (e.Status == WaitlistStatus.Waiting || e.Status == WaitlistStatus.Offered), cancellationToken);
        if (entry is null)
        {
            return Error.NotFound("You are not on the waitlist");
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (entry.Status == WaitlistStatus.Offered)
            {
                // The offer is given back: its seats are free again.
                var order = await db.Orders.SingleAsync(o => o.Id == entry.OfferOrderId, cancellationToken);
                if (await db.Checkouts.AnyAsync(c => c.OrderId == order.Id && c.Step != CheckoutStep.Failed, cancellationToken))
                {
                    return Error.Conflict("order_state_invalid", "The offered seats are being paid for");
                }

                order.Expire();
                await db.SeatClaims.Where(c => c.OrderId == order.Id).ExecuteDeleteAsync(cancellationToken);
            }

            entry.Status = WaitlistStatus.Left;
            entry.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception e) when (TicketingDb.IsConflict(e))
        {
            return Error.Conflict("order_state_invalid", "The waitlist entry changed. Try again");
        }

        // The seats go to the next in line.
        await waitlist.OfferAsync(command.EventId, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<WaitlistResponse>> Handle(GetWaitlistQuery query, CancellationToken cancellationToken)
    {
        await waitlist.ReconcileAsync(query.EventId, cancellationToken);
        var entry = await db.WaitlistEntries.AsNoTracking()
            .Where(e => e.EventId == query.EventId && e.CustomerId == query.CustomerId)
            .OrderByDescending(e => e.JoinedAt).FirstOrDefaultAsync(cancellationToken);
        if (entry is null)
        {
            return Error.NotFound("You are not on the waitlist");
        }

        int? position = null;
        if (entry.Status == WaitlistStatus.Waiting)
        {
            position = 1 + await db.WaitlistEntries.CountAsync(e => e.EventId == entry.EventId
                && e.Status == WaitlistStatus.Waiting
                && (e.JoinedAt < entry.JoinedAt || (e.JoinedAt == entry.JoinedAt && e.Id.CompareTo(entry.Id) < 0)), cancellationToken);
        }

        DateTimeOffset? expires = null;
        if (entry.OfferOrderId is { } orderId)
        {
            expires = await db.Orders.AsNoTracking().Where(o => o.Id == orderId).Select(o => (DateTimeOffset?)o.ExpiresAt)
                .SingleOrDefaultAsync(cancellationToken);
        }

        return new WaitlistResponse(entry.Status.ToString(), entry.Seats, entry.AcceptFewer, position, entry.OfferOrderId, expires);
    }
}
