using System.Text.Json;
using TixHub.BuildingBlocks.Diagnostics;

namespace TixHub.Ticketing.Refunds;

internal static class CancellationStaging
{
    /// <summary>
    /// Cancels the order, and adds its refund and its message to be saved with it.
    /// The tickets and the seat claims are changed by the caller, for one order or many.
    /// </summary>
    public static bool Stage(
        TicketingDb db, Order order, Guid chargeRequestId, RefundReason reason, decimal amount, DateTimeOffset now)
    {
        if (!order.Cancel())
        {
            return false;
        }

        var refund = new Refund
        {
            Id = Guid.CreateVersion7(),
            OrderId = order.Id,
            CustomerId = order.CustomerId,
            EventId = order.EventId,
            Reason = reason,
            Amount = amount,
            ChargeRequestId = chargeRequestId,
            RequestId = Guid.CreateVersion7(),
            Status = RefundStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
            TraceId = Tracing.CurrentTraceId,
        };
        db.Refunds.Add(refund);
        db.Outbox.Add(new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            Type = "OrderCancelled",
            Payload = JsonSerializer.Serialize(new
            {
                orderId = order.Id, customerId = order.CustomerId, eventId = order.EventId,
                confirmedAt = order.ConfirmedAt, refundAmount = amount, reason = reason.ToString(),
                lines = order.Seats.Select(s => new { categoryId = s.CategoryId, price = s.Price }),
            }),
            OccurredAt = now,
            TraceId = Tracing.CurrentTraceId,
        });
        return true;
    }
}
