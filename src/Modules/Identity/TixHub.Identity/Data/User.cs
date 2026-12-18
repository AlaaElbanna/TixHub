using Microsoft.AspNetCore.Identity;

namespace TixHub.Identity.Data;

/// <summary>A registered user. Passwords, lockout and roles are handled by ASP.NET Core Identity.</summary>
internal sealed class User : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
}
