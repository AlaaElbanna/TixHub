using TixHub.Catalog.Contracts;

namespace TixHub.Catalog.Shared;

internal sealed class CatalogEvents(CatalogDb db) : ICatalogEvents
{
    public async Task<IReadOnlyList<EventBrief>> GetStartingBetweenAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var ids = await db.Events.AsNoTracking()
            .Where(e => e.StartsAt >= from && e.StartsAt < to
                && (e.State == EventState.Published || e.State == EventState.OnSale || e.State == EventState.SoldOut))
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);
        var list = new List<EventBrief>();
        foreach (var id in ids)
        {
            if (await GetAsync(id, cancellationToken) is { } brief)
            {
                list.Add(brief);
            }
        }

        return list;
    }

    public async Task<EventBrief?> GetAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var e = await db.Events.AsNoTracking().Include(x => x.Categories)
            .SingleOrDefaultAsync(x => x.Id == eventId && x.State != EventState.Draft, cancellationToken);
        if (e is null)
        {
            return null;
        }

        var venue = await db.Venues.AsNoTracking().SingleAsync(v => v.Id == e.VenueId, cancellationToken);
        return new EventBrief(e.Id, e.Title, e.StartsAt, e.EndsAt, venue.Name, venue.Address, venue.City,
            e.State == EventState.Cancelled, e.Categories.Select(c => new CategoryBrief(c.Id, c.Name)).ToList());
    }

    public Task<GateEvent?> GetForGateAsync(Guid eventId, Guid userId, CancellationToken cancellationToken) =>
        (from a in db.GateAssignments.AsNoTracking()
         join e in db.Events.AsNoTracking() on a.EventId equals e.Id
         where a.EventId == eventId && a.UserId == userId
         select new GateEvent(e.Id, e.StartsAt, e.EndsAt, e.State == EventState.Cancelled))
        .SingleOrDefaultAsync(cancellationToken);

    public Task<bool> IsOrganizerAsync(Guid eventId, Guid organizerId, CancellationToken cancellationToken) =>
        db.Events.AsNoTracking().AnyAsync(e => e.Id == eventId && e.OrganizerId == organizerId, cancellationToken);
}
