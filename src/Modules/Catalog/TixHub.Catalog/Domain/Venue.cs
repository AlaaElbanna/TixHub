namespace TixHub.Catalog.Domain;

internal sealed record RowKey(string Section, string Row)
{
    public static IEqualityComparer<RowKey> Comparer { get; } = new IgnoreCase();

    private sealed class IgnoreCase : IEqualityComparer<RowKey>
    {
        public bool Equals(RowKey? x, RowKey? y) =>
            string.Equals(x?.Section, y?.Section, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x?.Row, y?.Row, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(RowKey key) => HashCode.Combine(
            key.Section.ToUpperInvariant(), key.Row.ToUpperInvariant());
    }
}

/// <summary>A row of the layout and how many seats it has, numbered from 1.</summary>
internal sealed record RowSpec(string Section, string Row, int Seats);

internal sealed class Seat
{
    private Seat() { }

    public Seat(Guid venueId, string section, string row, int number)
    {
        Id = Guid.CreateVersion7();
        VenueId = venueId;
        Section = section;
        Row = row;
        Number = number;
    }

    public Guid Id { get; private set; }
    public Guid VenueId { get; private set; }
    public string Section { get; private set; } = "";
    public string Row { get; private set; } = "";
    public int Number { get; private set; }
}

internal sealed class Venue
{
    private readonly List<Seat> _seats = [];

    private Venue() { }

    public Venue(Guid organizerId, string name, string address, string city, int capacity)
    {
        Id = Guid.CreateVersion7();
        OrganizerId = organizerId;
        Name = name.Trim();
        Address = address.Trim();
        City = city.Trim();
        Capacity = capacity;
    }

    public Guid Id { get; private set; }
    public Guid OrganizerId { get; private set; }
    public string Name { get; private set; } = "";
    public string Address { get; private set; } = "";
    public string City { get; private set; } = "";
    public int Capacity { get; private set; }

    /// <summary>Grows with every saved layout, so a save made on an old layout can be refused.</summary>
    public int LayoutVersion { get; private set; }

    public IReadOnlyList<Seat> Seats => _seats;

    /// <summary>Replaces the layout. Seats with the same section, row and number are kept.</summary>
    public Result SetLayout(IReadOnlyCollection<RowSpec> rows)
    {
        var total = rows.Sum(r => (long)r.Seats);
        if (total > Capacity)
        {
            return Error.Validation(new Dictionary<string, string[]>
            {
                ["sections"] = [$"The layout has {total} seats, more than the capacity of {Capacity}."],
            });
        }

        var wanted = rows.ToDictionary(r => new RowKey(r.Section, r.Row), r => r.Seats, RowKey.Comparer);
        _seats.RemoveAll(s => !wanted.TryGetValue(new RowKey(s.Section, s.Row), out var count) || s.Number > count);

        var existing = _seats.GroupBy(s => new RowKey(s.Section, s.Row), RowKey.Comparer)
            .ToDictionary(g => g.Key, g => g.Select(s => s.Number).ToHashSet(), RowKey.Comparer);
        foreach (var row in rows)
        {
            var numbers = existing.GetValueOrDefault(new RowKey(row.Section, row.Row));
            for (var number = 1; number <= row.Seats; number++)
            {
                if (numbers?.Contains(number) != true)
                {
                    _seats.Add(new Seat(Id, row.Section, row.Row, number));
                }
            }
        }

        LayoutVersion++;
        return Result.Success();
    }
}
