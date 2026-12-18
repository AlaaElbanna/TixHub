using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TixHub.BuildingBlocks.Diagnostics;
using TixHub.BuildingBlocks.Messaging;
using TixHub.Catalog.Contracts;
using TixHub.Identity.Contracts;
using TixHub.Ticketing.Contracts;

namespace TixHub.Notifications;

/// <summary>Writes notifications. Sending is the job's work, so a provider outage never touches a purchase.</summary>
internal sealed class NotificationWriter(NotificationsDb db, IUserDirectory users, TimeProvider time, IConfiguration configuration)
{
    public string WebUrl => (configuration["Notifications:WebUrl"] ?? "http://localhost:4200").TrimEnd('/');

    /// <summary>False when the same notification already exists.</summary>
    public async Task<bool> AddAsync(
        string dedup, Guid recipientId, string subject, string body, NotificationStatus status, CancellationToken cancellationToken)
    {
        var user = (await users.FindByIdsAsync([recipientId], cancellationToken)).FirstOrDefault();
        if (user is null)
        {
            return false;
        }

        var now = time.GetUtcNow();
        db.Notifications.Add(new Notification
        {
            Id = Guid.CreateVersion7(),
            Dedup = dedup,
            RecipientId = recipientId,
            Email = user.Email,
            Subject = subject,
            Body = $"Hello {user.FullName},\n\n{body}\n\nTixHub",
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
            NextAttemptAt = now,
            TraceId = Tracing.CurrentTraceId,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (NotificationsDb.IsDuplicate(e))
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}

internal sealed class OrderConfirmedHandler(NotificationWriter writer, ITicketingQueries orders, ICatalogEvents catalog)
    : IMessageHandler
{
    private sealed record Payload(Guid OrderId);

    public string Type => "OrderConfirmed";

    public async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<Payload>(message.Payload, JsonSerializerOptions.Web)!;
        // Only about an order that exists and is confirmed.
        var order = await orders.GetOrderAsync(payload.OrderId, cancellationToken);
        if (order is not { Status: "Confirmed" })
        {
            return;
        }

        var brief = await catalog.GetAsync(order.EventId, cancellationToken);
        var where = brief is null ? "" : $"\nWhen: {brief.StartsAt:f} UTC\nWhere: {brief.Venue}, {brief.City}";
        await writer.AddAsync($"OrderConfirmed:{order.OrderId}", order.CustomerId,
            $"Your tickets for {order.EventTitle}",
            $"Your order is confirmed: {order.EventTitle}.{where}\nSeats: {string.Join(", ", order.Seats)}\n" +
            $"Total: {order.Total:0.00} {order.Currency}\nYour tickets: {writer.WebUrl}/orders/{order.OrderId}",
            NotificationStatus.Pending, cancellationToken);
    }
}

internal sealed class OrderCancelledHandler(NotificationWriter writer, ITicketingQueries orders) : IMessageHandler
{
    private sealed record Payload(Guid OrderId, Guid EventId, decimal RefundAmount, string Reason);

    public string Type => "OrderCancelled";

    public async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<Payload>(message.Payload, JsonSerializerOptions.Web)!;
        var order = await orders.GetOrderAsync(payload.OrderId, cancellationToken);
        if (order is not { Status: "Cancelled" })
        {
            return;
        }

        if (payload.Reason == "EventCancelled")
        {
            // One email for each buyer and event, however many orders they had.
            await writer.AddAsync($"EventCancelled:{payload.EventId}:{order.CustomerId}", order.CustomerId,
                $"Cancelled: {order.EventTitle}",
                $"{order.EventTitle} was cancelled by the organizer.\nAll your orders for it are refunded in full. The money reaches you within a few days.",
                NotificationStatus.Pending, cancellationToken);
            return;
        }

        var why = payload.Reason == "EventCancelled"
            ? "The event was cancelled, so you are refunded in full."
            : "You cancelled your order.";
        await writer.AddAsync($"OrderCancelled:{order.OrderId}", order.CustomerId,
            $"Cancelled: {order.EventTitle}",
            $"{why}\nRefund: {payload.RefundAmount:0.00} {order.Currency}. It reaches you within a few days.\nSeats: {string.Join(", ", order.Seats)}\nYour order: {writer.WebUrl}/orders/{order.OrderId}",
            NotificationStatus.Pending, cancellationToken);
    }
}

internal sealed class WaitlistOfferedHandler(NotificationWriter writer) : IMessageHandler
{
    private sealed record Payload(Guid OrderId, Guid CustomerId, Guid EventId, int Seats, int Wanted, DateTimeOffset ExpiresAt);

    public string Type => "WaitlistOffered";

    public async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var offer = JsonSerializer.Deserialize<Payload>(message.Payload, JsonSerializerOptions.Web)!;
        var fewer = offer.Seats < offer.Wanted ? $" (you asked for {offer.Wanted})" : "";
        await writer.AddAsync($"WaitlistOffer:{offer.OrderId}", offer.CustomerId,
            "Seats are available for you",
            $"{offer.Seats} seat(s){fewer} are being held for you until {offer.ExpiresAt:t} UTC.\nPay before then: {writer.WebUrl}/orders/{offer.OrderId}",
            NotificationStatus.Pending, cancellationToken);
    }
}

internal sealed class EventTimeChangedHandler(
    NotificationWriter writer, ITicketingQueries orders, ICatalogEvents catalog, TimeProvider time) : IMessageHandler
{
    private sealed record Payload(Guid EventId, string Title, DateTimeOffset OldStartsAt, DateTimeOffset NewStartsAt);

    public string Type => "EventTimeChanged";

    public async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var change = JsonSerializer.Deserialize<Payload>(message.Payload, JsonSerializerOptions.Web)!;
        var brief = await catalog.GetAsync(change.EventId, cancellationToken);
        if (brief is null or { Cancelled: true })
        {
            return;
        }

        // A change that lands within 24 hours of the start is itself the reminder.
        var covers = change.NewStartsAt - time.GetUtcNow() <= Reminders.Lead;
        foreach (var order in await orders.GetConfirmedOrdersAsync(change.EventId, cancellationToken))
        {
            await writer.AddAsync($"TimeChanged:{message.Id}:{order.OrderId}", order.CustomerId,
                $"New time for {change.Title}",
                $"The time of {change.Title} has changed.\nWas: {change.OldStartsAt:f} UTC\nNow: {change.NewStartsAt:f} UTC\n" +
                $"Where: {brief.Venue}, {brief.City}\nYour order: {writer.WebUrl}/orders/{order.OrderId}",
                NotificationStatus.Pending, cancellationToken);
            if (covers)
            {
                await writer.AddAsync(Reminders.Key(order.OrderId, change.NewStartsAt), order.CustomerId,
                    "", "", NotificationStatus.Skipped, cancellationToken);
            }
        }
    }
}

internal static class Reminders
{
    public static readonly TimeSpan Lead = TimeSpan.FromHours(24);

    public static string Key(Guid orderId, DateTimeOffset startsAt) =>
        $"Reminder:{orderId}:{startsAt.UtcTicks}";
}
