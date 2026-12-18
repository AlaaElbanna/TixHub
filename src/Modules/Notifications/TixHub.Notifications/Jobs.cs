using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TixHub.BuildingBlocks.Diagnostics;
using TixHub.Catalog.Contracts;
using TixHub.Ticketing.Contracts;

namespace TixHub.Notifications;

internal sealed class NotificationJobs(
    IServiceScopeFactory scopes, NotificationsDb db, ICatalogEvents catalog, ITicketingQueries orders,
    NotificationWriter writer, TimeProvider time, ILogger<NotificationJobs> logger)
{
    private const int Batch = 50;
    private static readonly TimeSpan Stale = TimeSpan.FromSeconds(60);

    /// <summary>Reminds the customers of events that start within 24 hours. Once per order and start time.</summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task RemindAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        foreach (var brief in await catalog.GetStartingBetweenAsync(now, now + Reminders.Lead, cancellationToken))
        {
            foreach (var order in await orders.GetConfirmedOrdersAsync(brief.EventId, cancellationToken))
            {
                await writer.AddAsync(Reminders.Key(order.OrderId, brief.StartsAt), order.CustomerId,
                    $"Reminder: {brief.Title} is tomorrow",
                    $"{brief.Title} starts at {brief.StartsAt:f} UTC.\nWhere: {brief.Venue}, {brief.Address}, {brief.City}\n" +
                    $"Your tickets: {writer.WebUrl}/orders/{order.OrderId}",
                    NotificationStatus.Pending, cancellationToken);
            }
        }
    }

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task SendAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var ids = await db.Notifications.AsNoTracking()
            .Where(n => (n.Status == NotificationStatus.Pending && n.NextAttemptAt <= now)
                || (n.Status == NotificationStatus.Sending && n.UpdatedAt <= now - Stale))
            .OrderBy(n => n.CreatedAt)
            .Select(n => n.Id)
            .Take(Batch)
            .ToListAsync(cancellationToken);

        // Several at once: the provider takes up to 3 seconds per message.
        await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
            async (id, ct) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<NotificationSender>().SendOneAsync(id, ct);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Sending notification {NotificationId} failed.", id);
                }
            });
    }
}

internal sealed class NotificationSender(
    NotificationsDb db, IMessageProvider provider, TimeProvider time, ILogger<NotificationSender> logger)
{
    public async Task SendOneAsync(Guid id, CancellationToken cancellationToken)
    {
        var n = await db.Notifications.SingleAsync(x => x.Id == id, cancellationToken);
        using var trace = Tracing.Continue(n.TraceId, "send notification");
        var now = time.GetUtcNow();

        // Stuck in Sending: the answer was lost. Ask the provider instead of guessing.
        if (n.Status == NotificationStatus.Sending)
        {
            if (await provider.WasSentAsync(n, cancellationToken))
            {
                n.Status = NotificationStatus.Sent;
                n.UpdatedAt = now;
                await db.SaveChangesAsync(CancellationToken.None);
                logger.LogInformation("Notification {NotificationId} had already been sent.", n.Id);
                return;
            }
        }
        else if (n.Status != NotificationStatus.Pending)
        {
            return;
        }

        n.Status = NotificationStatus.Sending;
        n.Attempts++;
        n.UpdatedAt = now;
        await db.SaveChangesAsync(CancellationToken.None);

        switch (await provider.SendEmailAsync(n, cancellationToken))
        {
            case SendOutcome.Sent:
                n.Status = NotificationStatus.Sent;
                break;
            case SendOutcome.NotSent:
                n.Status = NotificationStatus.Pending;
                n.NextAttemptAt = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(10 * Math.Pow(2, n.Attempts - 1), 300));
                logger.LogWarning("The provider did not send notification {NotificationId}. Trying again later.", n.Id);
                break;
            default:
                // Stays Sending. The next pass asks the provider before sending again.
                logger.LogWarning("No clear answer for notification {NotificationId}.", n.Id);
                break;
        }

        n.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(CancellationToken.None);
    }
}
