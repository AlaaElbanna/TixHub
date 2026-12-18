using Microsoft.Extensions.Caching.Hybrid;
using TixHub.Catalog.Outbox;

namespace TixHub.Catalog.CancelEvent;

internal sealed record CancelEventCommand(Guid OrganizerId, Guid EventId) : IRequest<Result>;

internal sealed class CancelEventHandler(CatalogDb db, TimeProvider time, HybridCache cache) : IRequestHandler<CancelEventCommand, Result>
{
    public Task<Result> Handle(CancelEventCommand command, CancellationToken cancellationToken) =>
        db.ChangeEventAsync(cache, command.OrganizerId, command.EventId,
            e =>
            {
                var wasDraft = e.State == EventState.Draft;
                var result = e.Cancel(time.GetUtcNow());

                // Saved with the change itself. Ticketing refunds the buyers after this request has answered.
                if (result.IsSuccess && !wasDraft)
                {
                    db.Outbox.Add(OutboxMessage.Create("EventCancelled", new { eventId = e.Id, title = e.Title }, time.GetUtcNow()));
                }

                return Task.FromResult(result);
            },
            cancellationToken);
}
