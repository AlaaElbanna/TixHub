namespace TixHub.Identity.Contracts;

/// <summary>Role names carried in the access token. Other modules use them in role policies.</summary>
public static class Roles
{
    public const string Customer = "Customer";
    public const string Organizer = "Organizer";
    public const string GateStaff = "GateStaff";
    public const string Administrator = "Administrator";

    public static readonly IReadOnlyList<string> All = [Customer, Organizer, GateStaff, Administrator];

    /// <summary>Roles an administrator can grant to a user (US-1.2).</summary>
    public static readonly IReadOnlyList<string> Grantable = [Organizer, GateStaff];
}
