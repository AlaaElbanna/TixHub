using FluentValidation;
using TixHub.Identity.Contracts;

namespace TixHub.Identity.GrantRole;

internal sealed class GrantRoleValidator : AbstractValidator<GrantRoleCommand>
{
    public GrantRoleValidator()
    {
        RuleFor(c => c.UserId).NotEmpty();
        RuleFor(c => c.Role)
            .Must(role => Roles.Grantable.Contains(role))
            .WithMessage($"Role must be one of: {string.Join(", ", Roles.Grantable)}.");
    }
}
