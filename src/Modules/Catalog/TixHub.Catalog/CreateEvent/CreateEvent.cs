namespace TixHub.Catalog.CreateEvent;

internal sealed record CreateEventCommand(
    Guid OrganizerId, Guid VenueId, string Title, string Description, string Category,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt)
    : IRequest<Result<CreateEventResponse>>, IEventDetails;

internal sealed record CreateEventResponse(Guid EventId);

internal sealed class CreateEventValidator : AbstractValidator<CreateEventCommand>
{
    public CreateEventValidator(TimeProvider time) => Include(new EventDetailsValidator(time));
}

internal sealed class CreateEventHandler(CatalogDb db, TimeProvider time)
    : IRequestHandler<CreateEventCommand, Result<CreateEventResponse>>
{
    public async Task<Result<CreateEventResponse>> Handle(CreateEventCommand command, CancellationToken cancellationToken)
    {
        var ownsVenue = await db.Venues.AnyAsync(
            v => v.Id == command.VenueId && v.OrganizerId == command.OrganizerId, cancellationToken);
        if (!ownsVenue)
        {
            return CatalogErrors.VenueNotFound;
        }

        var created = Event.Create(
            command.OrganizerId, command.VenueId, command.Title, command.Description, command.Category,
            command.StartsAt, command.EndsAt, time.GetUtcNow());
        db.Events.Add(created);
        await db.SaveChangesAsync(cancellationToken);
        return new CreateEventResponse(created.Id);
    }
}
