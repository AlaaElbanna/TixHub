using System.Security.Claims;

namespace TixHub.Catalog.ListGateEvents;

internal sealed record ListGateEventsQuery(Guid StaffId) : IRequest<Result<ListGateEventsResponse>>;

internal sealed record ListGateEventsResponse(IReadOnlyList<GateEventSummary> Events);

internal sealed record GateEventSummary(Guid Id, string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string State, string Venue);

/// <summary>The events a gate staff member is assigned to and can still scan for: not cancelled, not finished.</summary>
internal sealed class ListGateEventsHandler(CatalogDb db, TimeProvider time)
    : IRequestHandler<ListGateEventsQuery, Result<ListGateEventsResponse>>
{
    public async Task<Result<ListGateEventsResponse>> Handle(ListGateEventsQuery query, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var rows = await (
            from a in db.GateAssignments.AsNoTracking()
            join e in db.Events.AsNoTracking() on a.EventId equals e.Id
            join v in db.Venues.AsNoTracking() on e.VenueId equals v.Id
            where a.UserId == query.StaffId && e.State != EventState.Draft && e.State != EventState.Cancelled && e.EndsAt > now
            orderby e.StartsAt
            select new { e.Id, e.Title, e.StartsAt, e.EndsAt, e.State, Venue = v.Name })
            .ToListAsync(cancellationToken);

        return new ListGateEventsResponse(rows
            .Select(r => new GateEventSummary(r.Id, r.Title, r.StartsAt, r.EndsAt, r.State.ToString(), r.Venue))
            .ToList());
    }
}

internal static class ListGateEventsEndpoint
{
    public static void Map(IEndpointRouteBuilder gate) =>
        gate.MapGet("/gate-events", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListGateEventsQuery(user.UserId()), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("ListGateEvents");
}
