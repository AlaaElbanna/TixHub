using Microsoft.Extensions.Caching.Hybrid;

namespace TixHub.Catalog.SetLayout;

internal sealed record SectionSpec(string Name, IReadOnlyList<LayoutRow> Rows);

internal sealed record LayoutRow(string Name, int Seats);

internal sealed record SetLayoutCommand(Guid OrganizerId, Guid VenueId, int Version, IReadOnlyList<SectionSpec> Sections)
    : IRequest<Result<SetLayoutResponse>>;

internal sealed record SetLayoutResponse(int Version, int SeatCount);

internal sealed class SetLayoutValidator : AbstractValidator<SetLayoutCommand>
{
    public SetLayoutValidator()
    {
        RuleFor(c => c.Sections).Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(s => s.Count <= 100).WithMessage("At most 100 sections.")
            .Must(s => s.All(x => x is not null && IsName(x.Name) && x.Rows is { Count: > 0 and <= 200 }))
                .WithMessage("Every section needs a name of up to 50 characters and 1 to 200 rows.")
            .Must(s => s.SelectMany(x => x.Rows).All(r => r is not null && IsName(r.Name) && r.Seats is >= 1 and <= 500))
                .WithMessage("Every row needs a name of up to 50 characters and 1 to 500 seats.")
            .Must(s => Unique(s.Select(x => x.Name))).WithMessage("Section names must be different.")
            .Must(s => s.All(x => Unique(x.Rows.Select(r => r.Name))))
                .WithMessage("Row names must be different within a section.");
    }

    private static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 50;

    private static bool Unique(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return names.All(n => seen.Add(n.Trim()));
    }
}

internal sealed class SetLayoutHandler(CatalogDb db, TimeProvider time, HybridCache cache)
    : IRequestHandler<SetLayoutCommand, Result<SetLayoutResponse>>
{
    public async Task<Result<SetLayoutResponse>> Handle(SetLayoutCommand command, CancellationToken cancellationToken)
    {
        var venue = await db.Venues
            .Include(v => v.Seats)
            .SingleOrDefaultAsync(v => v.Id == command.VenueId && v.OrganizerId == command.OrganizerId, cancellationToken);
        if (venue is null)
        {
            return CatalogErrors.VenueNotFound;
        }

        var stale = Error.Conflict("layout_changed", "The layout was changed by someone else. Reload and try again");
        if (venue.LayoutVersion != command.Version)
        {
            return stale;
        }

        var now = time.GetUtcNow();
        var events = await db.Events
            .Include(e => e.Categories)
            .Where(e => e.VenueId == venue.Id && e.EndsAt > now
                && (e.State == EventState.Published || e.State == EventState.OnSale || e.State == EventState.SoldOut))
            .ToListAsync(cancellationToken);

        if (events.Any(e => e.SalesHaveOpened(now)))
        {
            return Error.Conflict("venue_has_open_sales",
                "The layout cannot change while an event at this venue has sales open");
        }

        var rows = command.Sections
            .SelectMany(s => s.Rows.Select(r => new RowSpec(s.Name.Trim(), r.Name.Trim(), r.Seats)))
            .ToList();

        // A published event must keep every seat in a category, so a new row would break it.
        var broken = events
            .Where(e =>
            {
                var covered = e.Categories.SelectMany(c => c.Rows).Select(r => r.Key).ToHashSet(RowKey.Comparer);
                return rows.Any(r => !covered.Contains(new RowKey(r.Section, r.Row)));
            })
            .Select(e => new { id = e.Id, title = e.Title })
            .ToList();
        if (broken.Count > 0)
        {
            return Error.Conflict("layout_breaks_published_event",
                "Published events would have seats without a ticket category", new { events = broken });
        }

        var set = venue.SetLayout(rows);
        if (!set.IsSuccess)
        {
            return set.Error;
        }

        if (!await db.TrySaveAsync(cancellationToken))
        {
            return stale;
        }

        await cache.RemoveVenueAsync(venue.Id);
        return new SetLayoutResponse(venue.LayoutVersion, venue.Seats.Count);
    }
}
