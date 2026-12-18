namespace TixHub.Identity.Contracts;

/// <summary>Claim names in the access token. Other modules read the user id from <see cref="UserId"/>.</summary>
public static class TokenClaims
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
}
