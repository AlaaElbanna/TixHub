using System.Buffers.Text;
using System.Security.Cryptography;

namespace TixHub.Ticketing.Domain;

internal static class Limits
{
    public const int SeatsPerCustomer = 6; // BR-3
    public static readonly TimeSpan Reservation = TimeSpan.FromMinutes(10); // BR-2
}

internal enum OrderStatus
{
    PendingPayment,
    Confirmed,
    Expired,
    Cancelled,
    Refunded,
}

internal sealed class OrderSeat
{
    public Guid SeatId { get; set; }
    public string Label { get; set; } = "";
    public decimal Price { get; set; }
    public Guid CategoryId { get; set; }
}

/// <summary>A reservation is an order that is waiting for payment.</summary>
internal sealed class Order
{
    private readonly List<OrderSeat> _seats = [];

    private Order() { }

    public Order(Guid customerId, SaleInfo sale, DateTimeOffset now, TimeSpan? hold = null)
    {
        Id = Guid.CreateVersion7();
        CustomerId = customerId;
        EventId = sale.EventId;
        EventTitle = sale.Title;
        Currency = sale.Currency;
        CreatedAt = now;
        ExpiresAt = now + (hold ?? Limits.Reservation);
        // The price is fixed here, when the seats are reserved (BR-9).
        _seats.AddRange(sale.Seats.Select(s => new OrderSeat
        {
            SeatId = s.SeatId,
            Label = $"{s.Section} / {s.Row} / {s.Number}",
            Price = s.Price,
            CategoryId = s.CategoryId,
        }));
        Total = _seats.Sum(s => s.Price);
    }

    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid EventId { get; private set; }
    public string EventTitle { get; private set; } = "";
    public OrderStatus Status { get; private set; }
    public decimal Total { get; private set; }
    public string Currency { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public IReadOnlyList<OrderSeat> Seats => _seats;

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public bool Confirm(DateTimeOffset now)
    {
        // Expired is allowed: a late payment whose seats are still free is honoured (F6).
        if (Status is not (OrderStatus.PendingPayment or OrderStatus.Expired))
        {
            return false;
        }

        Status = OrderStatus.Confirmed;
        ConfirmedAt = now;
        return true;
    }

    /// <summary>Only a confirmed order can be cancelled.</summary>
    public bool Cancel()
    {
        if (Status != OrderStatus.Confirmed)
        {
            return false;
        }

        Status = OrderStatus.Cancelled;
        return true;
    }

    public void Expire()
    {
        if (Status == OrderStatus.PendingPayment)
        {
            Status = OrderStatus.Expired;
        }
    }
}

/// <summary>
/// One held or sold seat. The database allows one claim per seat of an event (BR-1) and one per
/// customer slot, of which there are six (BR-3).
/// </summary>
internal sealed class SeatClaim
{
    public Guid EventId { get; set; }
    public Guid SeatId { get; set; }
    public Guid OrderId { get; set; }
    public Guid CustomerId { get; set; }
    public int Slot { get; set; }

    /// <summary>Null once the seat is sold.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
}

internal sealed class Ticket
{
    private Ticket() { }

    public Ticket(Order order, OrderSeat seat, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        OrderId = order.Id;
        EventId = order.EventId;
        EventTitle = order.EventTitle;
        CustomerId = order.CustomerId;
        SeatId = seat.SeatId;
        SeatLabel = seat.Label;
        // 128 random bits: codes cannot be guessed from one another (F7).
        Code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
        IssuedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid EventId { get; private set; }
    public string EventTitle { get; private set; } = "";
    public Guid CustomerId { get; private set; }
    public Guid SeatId { get; private set; }
    public string SeatLabel { get; private set; } = "";
    public string Code { get; private set; } = "";
    public DateTimeOffset IssuedAt { get; private set; }

    /// <summary>Set when the order is cancelled. A ticket with a date here is never valid (BR-7).</summary>
    public DateTimeOffset? InvalidatedAt { get; set; }

    /// <summary>Set once, by one conditional update at the gate (F13). Never changed after.</summary>
    public DateTimeOffset? AdmittedAt { get; set; }
    public string? AdmittedGate { get; set; }
    public Guid? AdmittedBy { get; set; }
}

internal enum ScanResult
{
    Admitted,
    Rejected,
}

/// <summary>One scan attempt at a gate, accepted or rejected (F13).</summary>
internal sealed class TicketScan
{
    private TicketScan() { }

    public TicketScan(Guid eventId, Guid? ticketId, string code, Guid staffId, string gate, DateTimeOffset now,
        ScanResult result, string? reason)
    {
        Id = Guid.CreateVersion7();
        EventId = eventId;
        TicketId = ticketId;
        Code = code.Length > 64 ? code[..64] : code;
        StaffId = staffId;
        Gate = gate;
        ScannedAt = now;
        Result = result;
        Reason = reason;
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }

    /// <summary>Null when the code matches no ticket.</summary>
    public Guid? TicketId { get; private set; }
    public string Code { get; private set; } = "";
    public Guid StaffId { get; private set; }
    public string Gate { get; private set; } = "";
    public DateTimeOffset ScannedAt { get; private set; }
    public ScanResult Result { get; private set; }
    public string? Reason { get; private set; }
}

internal enum CheckoutStep
{
    Charging,
    Paid,
    Completed,
    Failed,
    Refunding,
    Refunded,
}

/// <summary>Where one payment of an order has reached. The orchestrator moves it on.</summary>
internal sealed class Checkout
{
    /// <summary>Also the request id of the charge.</summary>
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid CustomerId { get; set; }
    public CheckoutStep Step { get; set; }
    public Guid RefundRequestId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? TraceId { get; set; }
}

internal sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? TraceId { get; set; }
}

internal enum RefundStatus
{
    Pending,
    Succeeded,
    /// <summary>Gave up after several attempts. Listed for the organizer, who can retry it.</summary>
    Failed,
}

internal enum RefundReason
{
    CustomerCancelled,
    EventCancelled,
}

/// <summary>
/// Money returned for one order. The unique order id makes "exactly once" a database rule.
/// <see cref="RequestId"/> changes only after the gateway clearly refused, never after silence.
/// </summary>
internal sealed class Refund
{
    public const int MaxAttempts = 5;

    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid EventId { get; set; }
    public RefundReason Reason { get; set; }
    public decimal Amount { get; set; }

    /// <summary>The charge that is being refunded.</summary>
    public Guid ChargeRequestId { get; set; }

    public Guid RequestId { get; set; }
    public RefundStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? TraceId { get; set; }

    /// <summary>What a customer gets back for cancelling: 90%, rounded down to the cent (BR-5, BR-11).</summary>
    public static decimal CustomerShare(decimal total) => Math.Floor(total * 0.9m * 100m) / 100m;
}

internal enum EventCancellationStatus
{
    Processing,
    Done,
}

/// <summary>An event that was cancelled by its organizer. The job works through its orders until none are left.</summary>
internal sealed class EventCancellation
{
    public Guid EventId { get; set; }
    public EventCancellationStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? TraceId { get; set; }
}

internal enum WaitlistStatus
{
    Waiting,
    /// <summary>Seats are held for this customer. The offer is an order of its own.</summary>
    Offered,
    /// <summary>All the wanted seats were bought.</summary>
    Fulfilled,
    /// <summary>The offer ended unused. The customer's turn is over.</summary>
    Expired,
    Left,
    /// <summary>The event was cancelled.</summary>
    Closed,
}

/// <summary>A customer waiting for seats of a sold-out event. The place in line is <see cref="JoinedAt"/> (BR-8).</summary>
internal sealed class WaitlistEntry
{
    public const int OfferMinutes = 15;

    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid CustomerId { get; set; }

    /// <summary>Seats still wanted. Less than at the start after a partial offer was bought.</summary>
    public int Seats { get; set; }

    public bool AcceptFewer { get; set; }
    public WaitlistStatus Status { get; set; }
    public DateTimeOffset JoinedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? OfferOrderId { get; set; }
    public string? TraceId { get; set; }

    public bool IsActive => Status is WaitlistStatus.Waiting or WaitlistStatus.Offered;
}
