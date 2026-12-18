using Microsoft.Extensions.Caching.Hybrid;

namespace TixHub.Catalog.SetTicketCategories;

internal sealed record RowRef(string Section, string Row);

internal sealed record CategoryInput(string Name, decimal Price, decimal? EarlyBirdPrice, IReadOnlyList<RowRef> Rows);

internal sealed record SetTicketCategoriesCommand(
    Guid OrganizerId, Guid EventId, DateTimeOffset? EarlyBirdEndsAt, IReadOnlyList<CategoryInput> Categories)
    : IRequest<Result>;

internal sealed class CategoryInputValidator : AbstractValidator<CategoryInput>
{
    public CategoryInputValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(50);
        RuleFor(c => c.Price).Money();
        RuleFor(c => c.EarlyBirdPrice!.Value).Money()
            .LessThan(c => c.Price).WithMessage("The early-bird price must be lower than the price.")
            .When(c => c.EarlyBirdPrice is not null)
            .OverridePropertyName("earlyBirdPrice");
        RuleFor(c => c.Rows).NotEmpty()
            .Must(rows => rows is null || rows.All(r => r is not null
                && !string.IsNullOrWhiteSpace(r.Section) && !string.IsNullOrWhiteSpace(r.Row)))
            .WithMessage("Every row needs a section and a row name.");
    }
}

internal sealed class SetTicketCategoriesValidator : AbstractValidator<SetTicketCategoriesCommand>
{
    public SetTicketCategoriesValidator()
    {
        RuleFor(c => c.Categories).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(c => c.Count <= 20).WithMessage("At most 20 categories.")
            .Must(c => c.All(x => x is not null)).WithMessage("A category is missing.")
            .Must(c => c.Select(x => x.Name?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == c.Count)
                .WithMessage("Category names must be different.");
        RuleForEach(c => c.Categories).SetValidator(new CategoryInputValidator());
        RuleFor(c => c.EarlyBirdEndsAt).NotNull()
            .When(c => c.Categories?.Any(x => x?.EarlyBirdPrice is not null) == true)
            .WithMessage("Say when the early-bird price ends.");
    }
}

internal sealed class SetTicketCategoriesHandler(CatalogDb db, TimeProvider time, HybridCache cache)
    : IRequestHandler<SetTicketCategoriesCommand, Result>
{
    public Task<Result> Handle(SetTicketCategoriesCommand command, CancellationToken cancellationToken) =>
        db.ChangeEventAsync(cache, command.OrganizerId, command.EventId,
            async e =>
            {
                var venueRows = await db.LockVenueRowsAsync(e.VenueId, cancellationToken);

                // Use the venue's own spelling of each section and row.
                var known = venueRows.ToDictionary(r => r, RowKey.Comparer);
                var categories = command.Categories
                    .Select(c => new CategorySpec(c.Name, c.Price, c.EarlyBirdPrice, c.Rows
                        .Select(r => new RowKey(r.Section.Trim(), r.Row.Trim()))
                        .Select(key => known.GetValueOrDefault(key, key))
                        .ToList()))
                    .ToList();

                return e.SetCategories(categories, command.EarlyBirdEndsAt, venueRows, time.GetUtcNow());
            },
            cancellationToken);
}
