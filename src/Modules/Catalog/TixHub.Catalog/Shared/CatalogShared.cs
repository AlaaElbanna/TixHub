using System.Security.Claims;
using Microsoft.Extensions.Caching.Hybrid;
using TixHub.Identity.Contracts;

namespace TixHub.Catalog.Shared;

internal static class UserClaims
{
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(TokenClaims.UserId)
            ?? throw new InvalidOperationException("The token has no user id."));
}

internal static class CatalogErrors
{
    public static readonly Error VenueNotFound = Error.NotFound("Venue not found");
    public static readonly Error EventNotFound = Error.NotFound("Event not found");
    public static readonly Error ChangedMeanwhile =
        Error.Conflict("changed_meanwhile", "Someone else changed this. Reload and try again");
}

internal sealed class CatalogOptions
{
    public const string Section = "Catalog";

    public string Currency { get; set; } = "EGP";
}

/// <summary>Keys and tags of the cached public data (docs/decisions/0008-catalog.md, section 8).</summary>
internal static class CatalogCache
{
    public static readonly HybridCacheEntryOptions Lifetime = new() { Expiration = TimeSpan.FromMinutes(5) };

    public static string EventTag(Guid eventId) => $"event:{eventId}";

    public static string VenueTag(Guid venueId) => $"venue:{venueId}";

    public static ValueTask RemoveEventAsync(this HybridCache cache, Guid eventId) =>
        cache.RemoveByTagAsync(EventTag(eventId));

    public static ValueTask RemoveVenueAsync(this HybridCache cache, Guid venueId) =>
        cache.RemoveByTagAsync(VenueTag(venueId));
}

internal static class ValidationRules
{
    public static IRuleBuilderOptions<T, decimal> Money<T>(this IRuleBuilder<T, decimal> rule) =>
        rule.GreaterThan(0).LessThanOrEqualTo(1_000_000)
            .Must(value => decimal.Round(value, 2) == value).WithMessage("Use at most two decimal places.");

    public static IRuleBuilderOptions<T, DateTimeOffset> WholeMinute<T>(this IRuleBuilder<T, DateTimeOffset> rule) =>
        rule.Must(value => value.Ticks % TimeSpan.TicksPerMinute == 0)
            .WithMessage("Choose a time to the minute, without seconds.");
}
