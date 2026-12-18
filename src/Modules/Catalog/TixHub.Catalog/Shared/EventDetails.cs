namespace TixHub.Catalog.Shared;

internal interface IEventDetails
{
    string Title { get; }
    string Description { get; }
    string Category { get; }
    DateTimeOffset StartsAt { get; }
    DateTimeOffset EndsAt { get; }
}

internal sealed class EventDetailsValidator : AbstractValidator<IEventDetails>
{
    public EventDetailsValidator(TimeProvider time)
    {
        RuleFor(c => c.Title).NotEmpty().MaximumLength(200);
        RuleFor(c => c.Description).NotEmpty().MaximumLength(4000);
        RuleFor(c => c.Category).NotEmpty().MaximumLength(50);
        RuleFor(c => c.StartsAt).Must(start => start > time.GetUtcNow()).WithMessage("The event must start in the future.");
        RuleFor(c => c.EndsAt).GreaterThan(c => c.StartsAt).WithMessage("The event must end after it starts.");
    }
}
