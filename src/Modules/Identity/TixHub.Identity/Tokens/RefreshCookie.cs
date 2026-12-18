using Microsoft.AspNetCore.Http;

namespace TixHub.Identity.Tokens;

/// <summary>
/// The refresh token travels only in this cookie: JavaScript cannot read it, and the browser
/// sends it only to the refresh endpoint. See docs/decisions/0006-authentication.md.
/// </summary>
internal static class RefreshCookie
{
    public const string Name = "tixhub_refresh";
    private const string Path = "/api/auth/refresh";

    public static void Set(HttpResponse response, string value, DateTimeOffset expiresAt) =>
        response.Cookies.Append(Name, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = Path,
            Expires = expiresAt,
        });

    public static void Clear(HttpResponse response) =>
        response.Cookies.Delete(Name, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = Path });
}
