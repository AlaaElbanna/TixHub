using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TixHub.BuildingBlocks.Messaging;
using TixHub.Ticketing.Checkouts;

namespace TixHub.Ticketing.Jobs;

/// <summary>The work that needs no user: expiring reservations, continuing payments, sending messages.</summary>
internal sealed class TicketingJobs(
    TicketingDb db, CheckoutOrchestrator orchestrator, TixHub.Ticketing.Refunds.EventCancellationProcessor cancellations, TixHub.Ticketing.Waitlist.WaitlistService waitlist, IServiceScopeFactory scopes,
    Microsoft.Extensions.Configuration.IConfiguration configuration, ICatalogSales catalog, IMessageTransport transport,
    TimeProvider time, ILogger<TicketingJobs> logger)
{
    private const int Batch = 200;

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task ExpireReservationsAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = await db.Orders
            .Where(o => o.Status == OrderStatus.PendingPayment && o.ExpiresAt <= now
                && !db.Checkouts.Any(c => c.OrderId == o.Id && c.Step != CheckoutStep.Failed))
            .Take(Batch)
            .ToListAsync(cancellationToken);
        var events = due.Select(o => o.EventId).Distinct().ToList();

        foreach (var order in due)
        {
            order.Expire();
        }

        var ids = due.Select(o => o.Id).ToList();
        await db.SaveChangesAsync(cancellationToken);
        await db.SeatClaims.Where(c => ids.Contains(c.OrderId)).ExecuteDeleteAsync(cancellationToken);

        foreach (var eventId in events)
        {
            await catalog.SetSoldOutAsync(eventId, false, cancellationToken);
            await waitlist.OfferAsync(eventId, cancellationToken);
        }
    }

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task ContinueCheckoutsAsync(CancellationToken cancellationToken)
    {
        // Leaves alone the ones a request is working on right now.
        var idle = time.GetUtcNow().AddSeconds(-20);
        var ids = await db.Checkouts.AsNoTracking()
            .Where(c => (c.Step == CheckoutStep.Charging || c.Step == CheckoutStep.Paid || c.Step == CheckoutStep.Refunding)
                && c.UpdatedAt <= idle)
            .Select(c => new { c.Id, c.TraceId })
            .Take(Batch)
            .ToListAsync(cancellationToken);

        foreach (var item in ids)
        {
            try
            {
                using var trace = TixHub.BuildingBlocks.Diagnostics.Tracing.Continue(item.TraceId, "continue checkout");
                await orchestrator.AdvanceAsync(item.Id, cancellationToken);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Continuing checkout {CheckoutId} failed.", item.Id);
            }
        }
    }
    /// <summary>Refunds that are not done yet: asked again, or sent again after a refusal.</summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task ContinueRefundsAsync(CancellationToken cancellationToken)
    {
        var started = time.GetUtcNow();
        var parallelism = configuration.GetValue("Refunds:Parallelism", 32);

        // Rounds of refunds, several at once: the gateway takes up to 5 seconds for each. Stops before the next run.
        while (time.GetUtcNow() - started < TimeSpan.FromSeconds(50))
        {
            var idle = time.GetUtcNow().AddSeconds(-20);
            var due = await db.Refunds.AsNoTracking()
                .Where(r => r.Status == RefundStatus.Pending && r.UpdatedAt <= idle)
                .Select(r => new { r.Id, r.TraceId })
                .Take(500)
                .ToListAsync(cancellationToken);
            if (due.Count == 0)
            {
                return;
            }

            await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
                async (item, ct) =>
                {
                    try
                    {
                        using var trace = TixHub.BuildingBlocks.Diagnostics.Tracing.Continue(item.TraceId, "continue refund");
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<TixHub.Ticketing.Refunds.RefundService>().AdvanceAsync(item.Id, ct);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        logger.LogError(e, "Continuing refund {RefundId} failed.", item.Id);
                    }
                });
        }
    }

    /// <summary>Offers free seats to waiting customers, and settles offers that were paid or ended.</summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task ProcessWaitlistsAsync(CancellationToken cancellationToken)
    {
        var events = await db.WaitlistEntries.AsNoTracking()
            .Where(e => e.Status == WaitlistStatus.Waiting || e.Status == WaitlistStatus.Offered)
            .Select(e => e.EventId).Distinct().ToListAsync(cancellationToken);
        foreach (var eventId in events)
        {
            try
            {
                await waitlist.OfferAsync(eventId, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Waitlist offers for event {EventId} failed.", eventId);
            }
        }
    }

    /// <summary>Works through the orders of cancelled events.</summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public Task ProcessEventCancellationsAsync(CancellationToken cancellationToken) =>
        cancellations.RunAsync(cancellationToken);

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task SendMessagesAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Outbox
            .Where(m => m.SentAt == null)
            .OrderBy(m => m.OccurredAt)
            .Take(Batch)
            .ToListAsync(cancellationToken);
        foreach (var message in pending)
        {
            try
            {
                await transport.PublishAsync(new Message(message.Id, message.Type, message.Payload, message.TraceId), cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Stays unsent and is tried again; the messages behind it are not held up.
                continue;
            }

            // Saved one by one: a crash repeats at most the last message.
            message.SentAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
