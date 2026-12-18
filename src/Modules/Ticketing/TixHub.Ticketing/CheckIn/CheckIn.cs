namespace TixHub.Ticketing.CheckIn;

internal sealed record ScanTicketCommand(Guid StaffId, Guid EventId, string Code, string Gate)
    : IRequest<Result<Admission>>;

internal sealed record Admission(Guid TicketId, string SeatLabel, string EventTitle, DateTimeOffset AdmittedAt, string Gate);

internal sealed class ScanTicketValidator : AbstractValidator<ScanTicketCommand>
{
    public ScanTicketValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(200);
        RuleFor(c => c.Gate).NotEmpty().MaximumLength(60);
    }
}

/// <summary>
/// Scanning a ticket at the gate (F13). A ticket is admitted once, by one conditional update, so two gates that scan it
/// at the same moment cannot both admit it. Every attempt by an assigned staff member is recorded.
/// </summary>
internal sealed class ScanTicketHandler(TicketingDb db, ICatalogEvents events, TimeProvider time)
    : IRequestHandler<ScanTicketCommand, Result<Admission>>
{
    /// <summary>Scans are accepted from this long before the start until the event ends.</summary>
    public static readonly TimeSpan OpensBeforeStart = TimeSpan.FromHours(2);

    public async Task<Result<Admission>> Handle(ScanTicketCommand command, CancellationToken cancellationToken)
    {
        var gateEvent = await events.GetForGateAsync(command.EventId, command.StaffId, cancellationToken);
        if (gateEvent is null)
        {
            return Error.Forbidden("You are not assigned to this event");
        }

        var now = time.GetUtcNow();
        var code = command.Code.Trim();
        var gate = command.Gate.Trim();
        var ticket = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Code == code, cancellationToken);

        async Task<Result<Admission>> RejectAsync(string reason, Error error)
        {
            db.TicketScans.Add(new TicketScan(command.EventId, ticket?.Id, code, command.StaffId, gate, now, ScanResult.Rejected, reason));
            await db.SaveChangesAsync(cancellationToken);
            return error;
        }

        if (ticket is null)
        {
            return await RejectAsync("ticket_not_found", Error.Conflict("ticket_not_found", "No ticket has this code"));
        }

        if (ticket.EventId != command.EventId)
        {
            return await RejectAsync("ticket_wrong_event",
                Error.Conflict("ticket_wrong_event", "This ticket is for another event", new { eventTitle = ticket.EventTitle }));
        }

        if (gateEvent.Cancelled || ticket.InvalidatedAt is not null)
        {
            var reason = gateEvent.Cancelled ? "event_cancelled" : "ticket_cancelled";
            return await RejectAsync(reason, Error.Conflict("ticket_invalid",
                gateEvent.Cancelled ? "The event was cancelled" : "This ticket was cancelled or refunded", new { reason }));
        }

        if (ticket.AdmittedAt is not null)
        {
            return await RejectAsync("ticket_already_used", AlreadyUsed(ticket));
        }

        if (now < gateEvent.StartsAt - OpensBeforeStart || now > gateEvent.EndsAt)
        {
            return await RejectAsync("outside_check_in_window", Error.Conflict("outside_check_in_window",
                "Check-in is open from 2 hours before the start until the event ends",
                new { opensAt = gateEvent.StartsAt - OpensBeforeStart, closesAt = gateEvent.EndsAt }));
        }

        // The one step that admits: only one caller changes the row, the others see 0 rows.
        var admitted = await db.Tickets
            .Where(t => t.Id == ticket.Id && t.AdmittedAt == null && t.InvalidatedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.AdmittedAt, now)
                .SetProperty(t => t.AdmittedGate, gate)
                .SetProperty(t => t.AdmittedBy, command.StaffId), cancellationToken);

        if (admitted == 1)
        {
            db.TicketScans.Add(new TicketScan(command.EventId, ticket.Id, code, command.StaffId, gate, now, ScanResult.Admitted, null));
            await db.SaveChangesAsync(cancellationToken);
            return new Admission(ticket.Id, ticket.SeatLabel, ticket.EventTitle, now, gate);
        }

        // Lost the race, or the order was cancelled a moment ago: read the ticket again for the reason.
        ticket = await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticket.Id, cancellationToken);
        return ticket.AdmittedAt is not null
            ? await RejectAsync("ticket_already_used", AlreadyUsed(ticket))
            : await RejectAsync("ticket_cancelled", Error.Conflict(
                "ticket_invalid", "This ticket was cancelled or refunded", new { reason = "ticket_cancelled" }));
    }

    private static Error AlreadyUsed(Ticket ticket) => Error.Conflict(
        "ticket_already_used", "This ticket was already used",
        new { firstScanAt = ticket.AdmittedAt, firstGate = ticket.AdmittedGate });
}
