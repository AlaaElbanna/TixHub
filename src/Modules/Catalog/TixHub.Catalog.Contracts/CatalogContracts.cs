namespace TixHub.Catalog.Contracts;

/// <summary>What the ticketing module may ask and tell the catalog about an event's sales.</summary>
public interface ICatalogSales
{
    /// <summary>Null when customers cannot see the event. Unknown seat ids are left out of the seats.</summary>
    Task<SaleInfo?> GetSaleAsync(Guid eventId, IReadOnlyCollection<Guid> seatIds, CancellationToken cancellationToken);

    /// <summary>Every seat of the event with its price now, for the waitlist. Null when customers cannot see the event.</summary>
    Task<SaleInfo?> GetAllSeatsAsync(Guid eventId, CancellationToken cancellationToken);

    Task SetSoldOutAsync(Guid eventId, bool soldOut, CancellationToken cancellationToken);
}

public sealed record SaleInfo(
    Guid EventId, string Title, DateTimeOffset StartsAt, bool SalesOpen, int SeatCount, string Currency,
    IReadOnlyList<SaleSeat> Seats);

/// <summary>A seat and its price at this moment (BR-9).</summary>
public sealed record SaleSeat(Guid SeatId, string Section, string Row, int Number, decimal Price, Guid CategoryId, string Category);

/// <summary>Implemented by ticketing: which seats of an event are held or sold, for the seat map.</summary>
public interface ISeatAvailability
{
    Task<IReadOnlyCollection<Guid>> TakenSeatsAsync(Guid eventId, CancellationToken cancellationToken);
}

/// <summary>What other modules may ask Catalog about an event.</summary>
public interface ICatalogEvents
{
    /// <summary>Events that are on sale or will be, starting in the given period. Never cancelled ones.</summary>
    Task<IReadOnlyList<EventBrief>> GetStartingBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    Task<EventBrief?> GetAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>Whether the organizer owns the event.</summary>
    Task<bool> IsOrganizerAsync(Guid eventId, Guid organizerId, CancellationToken cancellationToken);

    /// <summary>The times of an event for a gate staff member. Null when the user is not assigned to the event.</summary>
    Task<GateEvent?> GetForGateAsync(Guid eventId, Guid userId, CancellationToken cancellationToken);
}

public sealed record GateEvent(Guid EventId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool Cancelled);

public sealed record EventBrief(
    Guid EventId, string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Venue, string Address, string City,
    bool Cancelled, IReadOnlyList<CategoryBrief> Categories);

public sealed record CategoryBrief(Guid CategoryId, string Name);
