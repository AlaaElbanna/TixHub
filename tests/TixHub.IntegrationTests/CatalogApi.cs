using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Catalog.Scheduling;

namespace TixHub.IntegrationTests;

internal static class CatalogApi
{
    public static Task<HttpResponseMessage> CallAsync(
        this HttpClient client, HttpMethod method, string url, string? token = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(token is null ? request : request.WithToken(token));
    }

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    public static async Task<string> CodeAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.ProblemAsync()).GetProperty("code").GetString()!;
    }

    /// <summary>Registers a user, lets the administrator grant the role, and signs the user in again.</summary>
    public static async Task<(string Token, string Email)> UserWithRoleAsync(this HttpClient client, string role)
    {
        var email = Api.NewEmail();
        var id = await client.RegisterAsync(email);
        var admin = await client.AccessTokenAsync(TixHubFactory.AdminEmail, TixHubFactory.AdminPassword);
        var granted = await client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/roles", admin, new { role });
        Assert.Equal(HttpStatusCode.NoContent, granted.StatusCode);
        return (await client.AccessTokenAsync(email), email);
    }

    public static DateTimeOffset InDays(int days)
    {
        var time = DateTimeOffset.UtcNow.AddDays(days);
        return time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute));
    }

    public static object Layout(int version, params (string Row, int Seats)[] rows) => new
    {
        version,
        sections = new[] { new { name = "A", rows = rows.Select(r => new { name = r.Row, seats = r.Seats }) } },
    };

    public static async Task<Guid> VenueAsync(this HttpClient client, string token, string city = "Cairo")
    {
        var created = await (await client.CallAsync(HttpMethod.Post, "/api/venues", token,
            new { name = "Hall", address = "1 Main Street", city, capacity = 100 }))
            .JsonAsync(HttpStatusCode.Created);
        var id = created.GetProperty("venueId").GetGuid();
        await (await client.CallAsync(HttpMethod.Put, $"/api/venues/{id}/layout", token, Layout(0, ("1", 3), ("2", 4))))
            .JsonAsync();
        return id;
    }

    public static async Task<Guid> DraftEventAsync(this HttpClient client, string token, Guid venueId)
    {
        var created = await (await client.CallAsync(HttpMethod.Post, "/api/events", token, new
        {
            venueId,
            title = "Concert",
            description = "An evening of music",
            category = "Music",
            startsAt = InDays(10),
            endsAt = InDays(11),
        })).JsonAsync(HttpStatusCode.Created);
        return created.GetProperty("eventId").GetGuid();
    }

    public static Task<HttpResponseMessage> CategoriesAsync(
        this HttpClient client, string token, Guid eventId, params string[] rows) =>
        client.CallAsync(HttpMethod.Put, $"/api/events/{eventId}/ticket-categories", token, new
        {
            earlyBirdEndsAt = InDays(2),
            categories = new[]
            {
                new
                {
                    name = "Regular",
                    price = 100.50m,
                    earlyBirdPrice = 80m,
                    rows = rows.Select(r => new { section = "A", row = r }),
                },
            },
        });

    public static async Task<Guid> PublishedEventAsync(
        this HttpClient client, string token, Guid venueId, DateTimeOffset salesOpenAt)
    {
        var id = await client.DraftEventAsync(token, venueId);
        Assert.Equal(HttpStatusCode.NoContent, (await client.CategoriesAsync(token, id, "1", "2")).StatusCode);
        var published = await client.CallAsync(HttpMethod.Post, $"/api/events/{id}/publish", token, new { salesOpenAt });
        Assert.Equal(HttpStatusCode.NoContent, published.StatusCode);
        return id;
    }

    public static async Task RunEventTimesJobAsync(this TixHubFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EventTimesJob>().RunAsync(CancellationToken.None);
    }
}
