using TixHub.Identity.Contracts;

namespace TixHub.Catalog.ListGateStaff;

internal sealed record ListGateStaffQuery(Guid OrganizerId, Guid EventId) : IRequest<Result<ListGateStaffResponse>>;

internal sealed record ListGateStaffResponse(IReadOnlyList<GateStaffMember> GateStaff);

internal sealed record GateStaffMember(Guid UserId, string Email, string FullName);

internal sealed class ListGateStaffHandler(CatalogDb db, IUserDirectory users)
    : IRequestHandler<ListGateStaffQuery, Result<ListGateStaffResponse>>
{
    public async Task<Result<ListGateStaffResponse>> Handle(ListGateStaffQuery query, CancellationToken cancellationToken)
    {
        var owns = await db.Events.AnyAsync(
            e => e.Id == query.EventId && e.OrganizerId == query.OrganizerId, cancellationToken);
        if (!owns)
        {
            return CatalogErrors.EventNotFound;
        }

        var ids = await db.GateAssignments.AsNoTracking()
            .Where(a => a.EventId == query.EventId)
            .Select(a => a.UserId)
            .ToListAsync(cancellationToken);
        var found = await users.FindByIdsAsync(ids, cancellationToken);

        return new ListGateStaffResponse(found
            .OrderBy(u => u.Email)
            .Select(u => new GateStaffMember(u.Id, u.Email, u.FullName))
            .ToList());
    }
}
