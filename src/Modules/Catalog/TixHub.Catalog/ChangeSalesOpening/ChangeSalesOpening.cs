using Microsoft.Extensions.Caching.Hybrid;

namespace TixHub.Catalog.ChangeSalesOpening;

internal sealed record ChangeSalesOpeningCommand(Guid OrganizerId, Guid EventId, DateTimeOffset SalesOpenAt) : IRequest<Result>;

internal sealed class ChangeSalesOpeningValidator : AbstractValidator<ChangeSalesOpeningCommand>
{
    public ChangeSalesOpeningValidator() => RuleFor(c => c.SalesOpenAt).WholeMinute();
}
internal sealed class ChangeSalesOpeningHandler(CatalogDb db, TimeProvider time, HybridCache cache) : IRequestHandler<ChangeSalesOpeningCommand, Result>
{
    public Task<Result> Handle(ChangeSalesOpeningCommand command, CancellationToken cancellationToken) =>
        db.ChangeEventAsync(cache, command.OrganizerId, command.EventId,
            e => Task.FromResult(e.ChangeSalesOpening(command.SalesOpenAt, time.GetUtcNow())),
            cancellationToken);
}
