using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace TixHub.IntegrationTests;

/// <summary>Small helpers that call the API the way a client would.</summary>
internal static class Api
{
    public const string Password = "Passw0rd-123";
    public const string RefreshCookie = "tixhub_refresh";

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@tests.local";

    public static async Task<Guid> RegisterAsync(this HttpClient client, string email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email, password, fullName = "Test User" });
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetGuid();
    }

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    public static async Task<string> AccessTokenAsync(this HttpClient client, string email, string password = Password)
    {
        var response = await client.LoginAsync(email, password);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    public static HttpRequestMessage WithToken(this HttpRequestMessage request, string accessToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    public static Task<HttpResponseMessage> RefreshAsync(this HttpClient client, string? refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        if (refreshToken is not null)
        {
            request.Headers.Add("Cookie", $"{RefreshCookie}={refreshToken}");
        }

        return client.SendAsync(request);
    }

    /// <summary>The full Set-Cookie header for the refresh cookie.</summary>
    public static string RefreshSetCookie(this HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(RefreshCookie + "=", StringComparison.Ordinal));

    public static string RefreshTokenValue(this HttpResponseMessage response) =>
        response.RefreshSetCookie().Split(';')[0][(RefreshCookie.Length + 1)..];

    public static async Task<JsonElement> ProblemAsync(this HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Reads the claims inside an access token without checking its signature.</summary>
    public static JsonElement TokenPayload(string accessToken)
    {
        var payload = accessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))).RootElement;
    }

    public static IReadOnlyList<string> Roles(string accessToken) =>
        TokenPayload(accessToken).TryGetProperty("role", out var role)
            ? role.ValueKind == JsonValueKind.Array ? role.EnumerateArray().Select(r => r.GetString()!).ToList() : [role.GetString()!]
            : [];
}

internal static class LogoutApi
{
    public static Task<HttpResponseMessage> LogoutAsync(this HttpClient client, string? refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/api/auth/refresh");
        if (refreshToken is not null)
        {
            request.Headers.Add("Cookie", $"{Api.RefreshCookie}={refreshToken}");
        }

        return client.SendAsync(request);
    }
}
