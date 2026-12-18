using Microsoft.Extensions.Caching.Hybrid;

namespace TixHub.Catalog.PublishEvent;

internal sealed record PublishEventCommand(Guid OrganizerId, Guid EventId, DateTimeOffset SalesOpenAt) : IRequest<Result>;

internal sealed class PublishEventValidator : AbstractValidator<PublishEventCommand>
{
    public PublishEventValidator() => RuleFor(c => c.SalesOpenAt).WholeMinute();
}
internal sealed class PublishEventHandler(CatalogDb db, TimeProvider time, HybridCache cache) : IRequestHandler<PublishEventCommand, Result>
{
    public Task<Result> Handle(PublishEventCommand command, CancellationToken cancellationToken) =>
        db.ChangeEventAsync(cache, command.OrganizerId, command.EventId,
            async e => e.Publish(command.SalesOpenAt, await db.LockVenueRowsAsync(e.VenueId, cancellationToken), time.GetUtcNow()),
            cancellationToken);
}
