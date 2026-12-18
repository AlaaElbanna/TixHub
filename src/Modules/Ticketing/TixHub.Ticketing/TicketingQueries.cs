using TixHub.Ticketing.Contracts;

namespace TixHub.Ticketing;

internal sealed class TicketingQueries(TicketingDb db) : ITicketingQueries
{
    public async Task<IReadOnlyList<ConfirmedOrder>> GetConfirmedOrdersAsync(Guid eventId, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Where(o => o.EventId == eventId && o.Status == OrderStatus.Confirmed)
            .Select(o => new ConfirmedOrder(o.Id, o.CustomerId))
            .ToListAsync(cancellationToken);

    public async Task<OrderSummary?> GetOrderAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var o = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        return o is null
            ? null
            : new OrderSummary(o.Id, o.CustomerId, o.EventId, o.EventTitle, o.Status.ToString(), o.Total, o.Currency,
                o.Seats.Select(s => s.Label).ToList());
    }
}
