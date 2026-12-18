namespace TixHub.Catalog.ListEvents;

internal sealed record ListEventsQuery(
    string? City, string? Category, DateTimeOffset? From, DateTimeOffset? To, int Page, int PageSize)
    : IRequest<Result<ListEventsResponse>>;

internal sealed record ListEventsResponse(IReadOnlyList<EventSummary> Events, int Page, int PageSize, int Total);

internal sealed record EventSummary(
    Guid Id, string Title, string Category, string City, string Venue, DateTimeOffset StartsAt, string State);

internal sealed class ListEventsValidator : AbstractValidator<ListEventsQuery>
{
    public ListEventsValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(1, 100_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 50);
        RuleFor(q => q.To).GreaterThanOrEqualTo(q => q.From)
            .When(q => q.From is not null && q.To is not null)
            .WithMessage("The end of the range is before its start.");
    }
}

/// <summary>Upcoming events, sorted by date (US-4.1). Draft and cancelled events are never listed.</summary>
internal sealed class ListEventsHandler(CatalogDb db, TimeProvider time)
    : IRequestHandler<ListEventsQuery, Result<ListEventsResponse>>
{
    public async Task<Result<ListEventsResponse>> Handle(ListEventsQuery query, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var rows = db.Events.AsNoTracking()
            .Where(e => (e.State == EventState.Published || e.State == EventState.OnSale || e.State == EventState.SoldOut)
                && e.StartsAt > now)
            .Join(db.Venues, e => e.VenueId, v => v.Id, (e, v) => new { e, v });

        if (!string.IsNullOrWhiteSpace(query.City))
        {
            var city = query.City.Trim();
            rows = rows.Where(x => x.v.City == city);
        }

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            var category = query.Category.Trim();
            rows = rows.Where(x => x.e.Category == category);
        }

        if (query.From is { } from)
        {
            rows = rows.Where(x => x.e.StartsAt >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(x => x.e.StartsAt <= to);
        }

        var total = await rows.CountAsync(cancellationToken);
        var page = await rows
            .OrderBy(x => x.e.StartsAt).ThenBy(x => x.e.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new { x.e.Id, x.e.Title, x.e.Category, x.v.City, x.v.Name, x.e.StartsAt, x.e.State })
            .ToListAsync(cancellationToken);

        return new ListEventsResponse(
            page.Select(x => new EventSummary(x.Id, x.Title, x.Category, x.City, x.Name, x.StartsAt, x.State.ToString()))
                .ToList(),
            query.Page, query.PageSize, total);
    }
}
