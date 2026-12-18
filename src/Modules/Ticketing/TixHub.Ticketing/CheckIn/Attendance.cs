namespace TixHub.Ticketing.CheckIn;

internal sealed record AttendanceQuery(Guid OrganizerId, Guid EventId) : IRequest<Result<Attendance>>;

internal sealed record Attendance(
    int ValidTickets, int Admitted, int RejectedScans, IReadOnlyList<GateCount> Gates, DateTimeOffset At);

internal sealed record GateCount(string Gate, int Admitted);

/// <summary>Live attendance for the organizer (US-13.2). Read straight from the scans, so it does not lag.</summary>
internal sealed class AttendanceHandler(TicketingDb db, ICatalogEvents events, TimeProvider time)
    : IRequestHandler<AttendanceQuery, Result<Attendance>>
{
    public async Task<Result<Attendance>> Handle(AttendanceQuery query, CancellationToken cancellationToken)
    {
        if (!await events.IsOrganizerAsync(query.EventId, query.OrganizerId, cancellationToken))
        {
            return Error.NotFound("Event not found");
        }

        var valid = await db.Tickets.CountAsync(t => t.EventId == query.EventId && t.InvalidatedAt == null, cancellationToken);
        var gates = await db.Tickets.AsNoTracking()
            .Where(t => t.EventId == query.EventId && t.AdmittedAt != null)
            .GroupBy(t => t.AdmittedGate!)
            .Select(g => new GateCount(g.Key, g.Count()))
            .ToListAsync(cancellationToken);
        var rejected = await db.TicketScans.CountAsync(
            s => s.EventId == query.EventId && s.Result == ScanResult.Rejected, cancellationToken);

        return new Attendance(valid, gates.Sum(g => g.Admitted), rejected, gates.OrderBy(g => g.Gate).ToList(), time.GetUtcNow());
    }
}
