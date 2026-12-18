namespace TixHub.Ticketing.Refunds;

internal sealed record CancellationProgressQuery(Guid OrganizerId, Guid EventId) : IRequest<Result<CancellationProgress>>;

internal sealed record RetryRefundsCommand(Guid OrganizerId, Guid EventId) : IRequest<Result<int>>;

internal sealed record CancellationProgress(
    string Status, int Total, int Refunded, int Pending, int Failed, IReadOnlyList<FailedRefund> Failures);

internal sealed record FailedRefund(Guid OrderId, decimal Amount, int Attempts, string? LastError);

/// <summary>The organizer follows the refunds of a cancelled event and retries the ones that keep failing (US-9.2).</summary>
internal sealed class EventCancellationHandlers(TicketingDb db, ICatalogEvents events, TimeProvider time) :
    IRequestHandler<CancellationProgressQuery, Result<CancellationProgress>>,
    IRequestHandler<RetryRefundsCommand, Result<int>>
{
    private const int ListedFailures = 100;

    public async Task<Result<CancellationProgress>> Handle(CancellationProgressQuery query, CancellationToken cancellationToken)
    {
        if (!await events.IsOrganizerAsync(query.EventId, query.OrganizerId, cancellationToken))
        {
            return Error.NotFound("Event not found");
        }

        var cancellation = await db.EventCancellations.AsNoTracking()
            .SingleOrDefaultAsync(c => c.EventId == query.EventId, cancellationToken);
        if (cancellation is null)
        {
            return Error.NotFound("This event has not been cancelled");
        }

        var counts = await db.Refunds.AsNoTracking()
            .Where(r => r.EventId == query.EventId && r.Reason == RefundReason.EventCancelled)
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        int Of(RefundStatus status) => counts.FirstOrDefault(c => c.Status == status)?.Count ?? 0;

        // Orders the job has not reached yet are still to be refunded.
        var waiting = await db.Orders.CountAsync(
            o => o.EventId == query.EventId && o.Status == OrderStatus.Confirmed, cancellationToken);
        var failures = await db.Refunds.AsNoTracking()
            .Where(r => r.EventId == query.EventId && r.Reason == RefundReason.EventCancelled && r.Status == RefundStatus.Failed)
            .OrderBy(r => r.UpdatedAt)
            .Take(ListedFailures)
            .Select(r => new FailedRefund(r.OrderId, r.Amount, r.Attempts, r.LastError))
            .ToListAsync(cancellationToken);

        var (refunded, pending, failed) = (Of(RefundStatus.Succeeded), Of(RefundStatus.Pending) + waiting, Of(RefundStatus.Failed));
        return new CancellationProgress(cancellation.Status.ToString(), refunded + pending + failed, refunded, pending, failed, failures);
    }

    public async Task<Result<int>> Handle(RetryRefundsCommand command, CancellationToken cancellationToken)
    {
        if (!await events.IsOrganizerAsync(command.EventId, command.OrganizerId, cancellationToken))
        {
            return Error.NotFound("Event not found");
        }

        // Back to Pending, and due at once. A refund that failed is not partly done, so a new request is safe.
        var due = time.GetUtcNow().AddHours(-1);
        return await db.Refunds
            .Where(r => r.EventId == command.EventId && r.Reason == RefundReason.EventCancelled && r.Status == RefundStatus.Failed)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RefundStatus.Pending)
                .SetProperty(r => r.Attempts, 0)
                .SetProperty(r => r.UpdatedAt, due), cancellationToken);
    }
}
