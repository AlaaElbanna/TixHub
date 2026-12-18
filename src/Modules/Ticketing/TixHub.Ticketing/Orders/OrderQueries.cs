using QRCoder;

namespace TixHub.Ticketing.Orders;

internal sealed record OrderResponse(
    Guid Id, Guid EventId, string EventTitle, string Status, decimal Total, string Currency,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset ServerTime,
    string? Payment, string? PaymentReason, decimal? RefundAmount, string? RefundStatus,
    IReadOnlyList<OrderSeatResponse> Seats);

internal sealed record OrderSeatResponse(Guid SeatId, string Label, decimal Price);

internal sealed record TicketResponse(Guid Id, Guid OrderId, Guid EventId, string EventTitle, string Seat, string Code);

internal sealed record ListOrdersQuery(Guid CustomerId) : IRequest<Result<IReadOnlyList<OrderResponse>>>;

internal sealed record GetOrderQuery(Guid CustomerId, Guid OrderId) : IRequest<Result<OrderResponse>>;

internal sealed record ListTicketsQuery(Guid CustomerId) : IRequest<Result<IReadOnlyList<TicketResponse>>>;

internal sealed record GetTicketQrQuery(Guid CustomerId, Guid TicketId) : IRequest<Result<byte[]>>;

/// <summary>A customer reads their own orders and tickets only (F7).</summary>
internal sealed class OrderQueriesHandler(TicketingDb db, TimeProvider time) :
    IRequestHandler<ListOrdersQuery, Result<IReadOnlyList<OrderResponse>>>,
    IRequestHandler<GetOrderQuery, Result<OrderResponse>>,
    IRequestHandler<ListTicketsQuery, Result<IReadOnlyList<TicketResponse>>>,
    IRequestHandler<GetTicketQrQuery, Result<byte[]>>
{
    private const int MaxItems = 50;

    public async Task<Result<IReadOnlyList<OrderResponse>>> Handle(ListOrdersQuery query, CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.CustomerId == query.CustomerId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(MaxItems)
            .ToListAsync(cancellationToken);
        return await ToResponsesAsync(orders, cancellationToken);
    }

    public async Task<Result<OrderResponse>> Handle(GetOrderQuery query, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(
            o => o.Id == query.OrderId && o.CustomerId == query.CustomerId, cancellationToken);
        return order is null
            ? Error.NotFound("Order not found")
            : (await ToResponsesAsync([order], cancellationToken))[0];
    }

    public async Task<Result<IReadOnlyList<TicketResponse>>> Handle(ListTicketsQuery query, CancellationToken cancellationToken) =>
        await db.Tickets.AsNoTracking()
            .Where(t => t.CustomerId == query.CustomerId && t.InvalidatedAt == null)
            .OrderByDescending(t => t.IssuedAt).ThenBy(t => t.SeatLabel)
            .Take(MaxItems)
            .Select(t => new TicketResponse(t.Id, t.OrderId, t.EventId, t.EventTitle, t.SeatLabel, t.Code))
            .ToListAsync(cancellationToken);

    public async Task<Result<byte[]>> Handle(GetTicketQrQuery query, CancellationToken cancellationToken)
    {
        var code = await db.Tickets.AsNoTracking()
            .Where(t => t.Id == query.TicketId && t.CustomerId == query.CustomerId && t.InvalidatedAt == null)
            .Select(t => t.Code)
            .SingleOrDefaultAsync(cancellationToken);
        if (code is null)
        {
            return Error.NotFound("Ticket not found");
        }

        return QrImage.Png(code);
    }

    private async Task<List<OrderResponse>> ToResponsesAsync(List<Order> orders, CancellationToken cancellationToken)
    {
        var ids = orders.Select(o => o.Id).ToList();
        var checkouts = await db.Checkouts.AsNoTracking()
            .Where(c => ids.Contains(c.OrderId))
            .OrderBy(c => c.UpdatedAt)
            .ToListAsync(cancellationToken);
        var refundOf = await db.Refunds.AsNoTracking().Where(r => ids.Contains(r.OrderId)).ToDictionaryAsync(r => r.OrderId, cancellationToken);
        var now = time.GetUtcNow();

        return orders.Select(o =>
        {
            var last = checkouts.LastOrDefault(c => c.OrderId == o.Id);
            // Shown as expired as soon as the time is up, before the job has saved it.
            var paying = last is { Step: CheckoutStep.Charging or CheckoutStep.Paid };
            var status = o.Status == OrderStatus.PendingPayment && o.ExpiresAt <= now && !paying
                ? OrderStatus.Expired
                : o.Status;
            return new OrderResponse(
                o.Id, o.EventId, o.EventTitle, status.ToString(), o.Total, o.Currency, o.CreatedAt, o.ExpiresAt, now,
                last?.Step.ToString(), last?.Reason,
                refundOf.GetValueOrDefault(o.Id)?.Amount, refundOf.GetValueOrDefault(o.Id)?.Status.ToString(),
                o.Seats.Select(s => new OrderSeatResponse(s.SeatId, s.Label, s.Price)).ToList());
        }).ToList();
    }
}
