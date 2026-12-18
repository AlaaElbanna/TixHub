namespace TixHub.Ticketing.Contracts;

/// <summary>What other modules may ask Ticketing about orders.</summary>
public interface ITicketingQueries
{
    Task<IReadOnlyList<ConfirmedOrder>> GetConfirmedOrdersAsync(Guid eventId, CancellationToken cancellationToken);

    Task<OrderSummary?> GetOrderAsync(Guid orderId, CancellationToken cancellationToken);
}

public sealed record ConfirmedOrder(Guid OrderId, Guid CustomerId);

public sealed record OrderSummary(
    Guid OrderId, Guid CustomerId, Guid EventId, string EventTitle, string Status, decimal Total, string Currency,
    IReadOnlyList<string> Seats);
