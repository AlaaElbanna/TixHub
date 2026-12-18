namespace TixHub.Catalog.RemoveGateStaff;

internal sealed record RemoveGateStaffCommand(Guid OrganizerId, Guid EventId, Guid UserId) : IRequest<Result>;

internal sealed class RemoveGateStaffHandler(CatalogDb db) : IRequestHandler<RemoveGateStaffCommand, Result>
{
    public async Task<Result> Handle(RemoveGateStaffCommand command, CancellationToken cancellationToken)
    {
        var owns = await db.Events.AnyAsync(
            e => e.Id == command.EventId && e.OrganizerId == command.OrganizerId, cancellationToken);
        if (!owns)
        {
            return CatalogErrors.EventNotFound;
        }

        await db.GateAssignments
            .Where(a => a.EventId == command.EventId && a.UserId == command.UserId)
            .ExecuteDeleteAsync(cancellationToken);
        return Result.Success();
    }
}
