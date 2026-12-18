using FluentValidation;

namespace TixHub.Identity.SearchUsers;

internal sealed class SearchUsersValidator : AbstractValidator<SearchUsersQuery>
{
    public SearchUsersValidator() =>
        RuleFor(q => q.Email).NotEmpty().MinimumLength(2).MaximumLength(256);
}
