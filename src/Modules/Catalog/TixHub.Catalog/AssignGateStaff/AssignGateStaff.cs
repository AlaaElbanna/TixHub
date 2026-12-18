using TixHub.Identity.Contracts;

namespace TixHub.Catalog.AssignGateStaff;

internal sealed record AssignGateStaffCommand(Guid OrganizerId, Guid EventId, string Email) : IRequest<Result>;

internal sealed class AssignGateStaffValidator : AbstractValidator<AssignGateStaffCommand>
{
    public AssignGateStaffValidator() => RuleFor(c => c.Email).NotEmpty().EmailAddress().MaximumLength(256);
}

internal sealed class AssignGateStaffHandler(CatalogDb db, IUserDirectory users, TimeProvider time)
    : IRequestHandler<AssignGateStaffCommand, Result>
{
    public async Task<Result> Handle(AssignGateStaffCommand command, CancellationToken cancellationToken)
    {
        var e = await db.Events.AsNoTracking()
            .Where(x => x.Id == command.EventId && x.OrganizerId == command.OrganizerId)
            .Select(x => new { x.State, x.EndsAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (e is null)
        {
            return CatalogErrors.EventNotFound;
        }

        if (e.State is EventState.Completed or EventState.Cancelled || e.EndsAt <= time.GetUtcNow())
        {
            return Error.Conflict("event_state_invalid", "This is not allowed in the event's current state",
                new { state = (e.State == EventState.Cancelled ? e.State : EventState.Completed).ToString() });
        }

        // One answer for "no such user" and "not gate staff", so nobody learns who has an account.
        var user = await users.FindByEmailAsync(command.Email, cancellationToken);
        if (user is null || !user.Roles.Contains(Roles.GateStaff))
        {
            return new Error("gate_staff_not_found", "No gate staff with this email", ErrorType.NotFound);
        }

        var assigned = await db.GateAssignments.AnyAsync(
            a => a.EventId == command.EventId && a.UserId == user.Id, cancellationToken);
        if (!assigned)
        {
            db.GateAssignments.Add(new GateAssignment(command.EventId, user.Id));
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}
