namespace TixHub.Catalog.Domain;

internal enum EventState
{
    Draft,
    Published,
    OnSale,
    SoldOut,
    Completed,
    Cancelled,
}

internal sealed class CategoryRow
{
    private CategoryRow() { }

    public CategoryRow(string section, string row)
    {
        Section = section;
        Row = row;
    }

    public string Section { get; private set; } = "";
    public string Row { get; private set; } = "";
    public RowKey Key => new(Section, Row);
}

internal sealed record CategorySpec(string Name, decimal Price, decimal? EarlyBirdPrice, IReadOnlyList<RowKey> Rows);

internal sealed class TicketCategory
{
    private readonly List<CategoryRow> _rows = [];

    private TicketCategory() { }

    public TicketCategory(Guid eventId, CategorySpec spec)
    {
        Id = Guid.CreateVersion7();
        EventId = eventId;
        Name = spec.Name.Trim();
        Price = spec.Price;
        EarlyBirdPrice = spec.EarlyBirdPrice;
        _rows.AddRange(spec.Rows.Select(r => new CategoryRow(r.Section, r.Row)));
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public string Name { get; private set; } = "";
    public decimal Price { get; private set; }
    public decimal? EarlyBirdPrice { get; private set; }
    public IReadOnlyList<CategoryRow> Rows => _rows;
}

/// <summary>An event and its states (F3). Only the methods here change the state.</summary>
internal sealed class Event
{
    private readonly List<TicketCategory> _categories = [];

    private Event() { }

    public Guid Id { get; private set; }
    public Guid OrganizerId { get; private set; }
    public Guid VenueId { get; private set; }
    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Category { get; private set; } = "";
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }
    public EventState State { get; private set; }
    public DateTimeOffset? SalesOpenAt { get; private set; }
    public DateTimeOffset? EarlyBirdEndsAt { get; private set; }

    /// <summary>Set by every change, so that two changes at once conflict on the event's row version.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<TicketCategory> Categories => _categories;

    public static Event Create(
        Guid organizerId, Guid venueId, string title, string description, string category,
        DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset now)
    {
        var created = new Event { Id = Guid.CreateVersion7(), OrganizerId = organizerId, VenueId = venueId };
        created.Apply(title, description, category, startsAt, endsAt, now);
        return created;
    }

    /// <summary>Whether sales have opened, by the stored state or by the clock: the job may not have run yet.</summary>
    public bool SalesHaveOpened(DateTimeOffset now) =>
        State is EventState.OnSale or EventState.SoldOut
        || (State == EventState.Published && SalesOpenAt <= now);

    private bool IsEditable(DateTimeOffset now) =>
        State == EventState.Draft || (State == EventState.Published && !SalesHaveOpened(now));

    /// <summary>
    /// After sales open a new start must leave customers this long to cancel (BR-5 closes 48 hours before the start),
    /// so a move can never take the right to cancel away from someone who has already bought.
    /// </summary>
    public static readonly TimeSpan MinNoticeForMove = TimeSpan.FromHours(48);

    /// <summary>
    /// Title, description, category and times. Before sales open everything may change; after they open
    /// (On Sale or Sold Out, until the event starts) the same fields may change, but a new start needs notice.
    /// Prices, categories and seats stay locked once sales have opened.
    /// </summary>
    public Result UpdateDetails(
        string title, string description, string category,
        DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset now)
    {
        var afterSalesOpen = SalesHaveOpened(now) && State is (EventState.Published or EventState.OnSale or EventState.SoldOut);
        if (!IsEditable(now) && !(afterSalesOpen && StartsAt > now))
        {
            return InvalidState(now);
        }

        if (SalesOpenAt >= startsAt)
        {
            return Invalid("startsAt", "The event must start after sales open.");
        }

        if (afterSalesOpen && startsAt.ToUniversalTime() != StartsAt && startsAt < now + MinNoticeForMove)
        {
            return Invalid("startsAt", "After sales open, the new start must be at least 48 hours from now, so buyers can still cancel.");
        }

        Apply(title, description, category, startsAt, endsAt, now);
        return Result.Success();
    }

    public Result SetCategories(
        IReadOnlyCollection<CategorySpec> categories, DateTimeOffset? earlyBirdEndsAt,
        IReadOnlyCollection<RowKey> venueRows, DateTimeOffset now)
    {
        if (!IsEditable(now))
        {
            return InvalidState(now);
        }

        var assigned = categories.SelectMany(c => c.Rows).ToList();
        if (assigned.Count != assigned.Distinct(RowKey.Comparer).Count())
        {
            return Invalid("categories", "A row can belong to one category only.");
        }

        if (assigned.Except(venueRows, RowKey.Comparer).Any())
        {
            return Invalid("categories", "A category names a row that the venue does not have.");
        }

        // A published event keeps every seat in exactly one category.
        if (State == EventState.Published)
        {
            var missing = venueRows.Except(assigned, RowKey.Comparer).ToList();
            if (missing.Count > 0)
            {
                return SeatsNotCovered(missing);
            }
        }

        _categories.Clear();
        _categories.AddRange(categories.Select(c => new TicketCategory(Id, c)));
        EarlyBirdEndsAt = categories.Any(c => c.EarlyBirdPrice is not null) ? earlyBirdEndsAt?.ToUniversalTime() : null;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Publish(DateTimeOffset salesOpenAt, IReadOnlyCollection<RowKey> venueRows, DateTimeOffset now)
    {
        if (State != EventState.Draft || StartsAt <= now)
        {
            return InvalidState(now);
        }

        var covered = _categories.SelectMany(c => c.Rows).Select(r => r.Key).ToHashSet(RowKey.Comparer);
        var missing = venueRows.Where(r => !covered.Contains(r)).ToList();
        if (venueRows.Count == 0 || missing.Count > 0)
        {
            return SeatsNotCovered(missing);
        }

        if (salesOpenAt >= StartsAt)
        {
            return Invalid("salesOpenAt", "Sales must open before the event starts.");
        }

        State = EventState.Published;
        SalesOpenAt = salesOpenAt.ToUniversalTime();
        UpdatedAt = now;
        return Result.Success();
    }

    public Result ChangeSalesOpening(DateTimeOffset salesOpenAt, DateTimeOffset now)
    {
        if (State != EventState.Published || SalesHaveOpened(now))
        {
            return InvalidState(now);
        }

        if (salesOpenAt >= StartsAt)
        {
            return Invalid("salesOpenAt", "Sales must open before the event starts.");
        }

        SalesOpenAt = salesOpenAt.ToUniversalTime();
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Cancel(DateTimeOffset now)
    {
        if (State is EventState.Completed or EventState.Cancelled || (State != EventState.Draft && EndsAt <= now))
        {
            return InvalidState(now);
        }

        State = EventState.Cancelled;
        UpdatedAt = now;
        return Result.Success();
    }

    public bool OpenSales(DateTimeOffset now)
    {
        if (State != EventState.Published || SalesOpenAt > now)
        {
            return false;
        }

        State = EventState.OnSale;
        UpdatedAt = now;
        return true;
    }

    /// <summary>Sold Out, and back to On Sale when seats become free.</summary>
    public bool SetSoldOut(bool soldOut, DateTimeOffset now)
    {
        var next = soldOut ? EventState.SoldOut : EventState.OnSale;
        if (!SalesHaveOpened(now) || State == next || (!soldOut && State != EventState.SoldOut))
        {
            return false;
        }

        State = next;
        UpdatedAt = now;
        return true;
    }

    public bool Complete(DateTimeOffset now)
    {
        if (State is not (EventState.Published or EventState.OnSale or EventState.SoldOut) || EndsAt > now)
        {
            return false;
        }

        State = EventState.Completed;
        UpdatedAt = now;
        return true;
    }

    private void Apply(
        string title, string description, string category,
        DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset now)
    {
        Title = title.Trim();
        Description = description.Trim();
        Category = category.Trim();
        StartsAt = startsAt.ToUniversalTime();
        EndsAt = endsAt.ToUniversalTime();
        UpdatedAt = now;
    }

    private Error InvalidState(DateTimeOffset now) => Error.Conflict(
        "event_state_invalid", "This is not allowed in the event's current state",
        new { state = (State == EventState.Published && SalesHaveOpened(now) ? EventState.OnSale : State).ToString() });

    private static Error SeatsNotCovered(IReadOnlyCollection<RowKey> rows) => Error.Conflict(
        "seats_not_covered", "Every seat of the venue must be in exactly one ticket category",
        new { rows = rows.Select(r => new { section = r.Section, row = r.Row }) });

    private static Error Invalid(string field, string message) =>
        Error.Validation(new Dictionary<string, string[]> { [field] = [message] });
}

internal sealed class GateAssignment
{
    private GateAssignment() { }

    public GateAssignment(Guid eventId, Guid userId)
    {
        EventId = eventId;
        UserId = userId;
    }

    public Guid EventId { get; private set; }
    public Guid UserId { get; private set; }
}
