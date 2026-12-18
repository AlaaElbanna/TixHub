using Microsoft.Extensions.Caching.Hybrid;
using TixHub.Catalog.Outbox;

namespace TixHub.Catalog.UpdateEvent;

internal sealed record UpdateEventCommand(
    Guid OrganizerId, Guid EventId, string Title, string Description, string Category,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt)
    : IRequest<Result>, IEventDetails;

internal sealed class UpdateEventValidator : AbstractValidator<UpdateEventCommand>
{
    public UpdateEventValidator(TimeProvider time) => Include(new EventDetailsValidator(time));
}

internal sealed class UpdateEventHandler(CatalogDb db, TimeProvider time, HybridCache cache)
    : IRequestHandler<UpdateEventCommand, Result>
{
    public Task<Result> Handle(UpdateEventCommand command, CancellationToken cancellationToken) =>
        db.ChangeEventAsync(cache, command.OrganizerId, command.EventId,
            e =>
            {
                var before = e.StartsAt;
                var result = e.UpdateDetails(
                    command.Title, command.Description, command.Category,
                    command.StartsAt, command.EndsAt, time.GetUtcNow());

                // Saved with the change itself, so the message exists exactly when the new time does.
                if (result.IsSuccess && e.StartsAt != before && e.State != EventState.Draft)
                {
                    db.Outbox.Add(OutboxMessage.Create("EventTimeChanged",
                        new { eventId = e.Id, title = e.Title, oldStartsAt = before, newStartsAt = e.StartsAt },
                        time.GetUtcNow()));
                }

                return Task.FromResult(result);
            },
            cancellationToken);
}
