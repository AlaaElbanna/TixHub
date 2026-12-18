namespace TixHub.Catalog.CreateVenue;

internal sealed record CreateVenueCommand(Guid OrganizerId, string Name, string Address, string City, int Capacity)
    : IRequest<Result<CreateVenueResponse>>;

internal sealed record CreateVenueResponse(Guid VenueId);

internal sealed class CreateVenueValidator : AbstractValidator<CreateVenueCommand>
{
    public CreateVenueValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Address).NotEmpty().MaximumLength(300);
        RuleFor(c => c.City).NotEmpty().MaximumLength(100);
        RuleFor(c => c.Capacity).InclusiveBetween(1, 100_000);
    }
}

internal sealed class CreateVenueHandler(CatalogDb db) : IRequestHandler<CreateVenueCommand, Result<CreateVenueResponse>>
{
    public async Task<Result<CreateVenueResponse>> Handle(CreateVenueCommand command, CancellationToken cancellationToken)
    {
        var venue = new Venue(command.OrganizerId, command.Name, command.Address, command.City, command.Capacity);
        db.Venues.Add(venue);
        await db.SaveChangesAsync(cancellationToken);
        return new CreateVenueResponse(venue.Id);
    }
}
