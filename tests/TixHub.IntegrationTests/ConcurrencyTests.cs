using System.Net;
using TixHub.Identity.Contracts;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

/// <summary>NFR-2: a hundred customers go for the same seat and exactly one gets it.</summary>
[Collection(ApiCollection.Name)]
public sealed class ConcurrencyTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    [Fact]
    public async Task One_hundred_customers_on_one_seat_give_exactly_one_reservation()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seat = map.GetProperty("sections")[0].GetProperty("rows")[0].GetProperty("seats")[0].GetProperty("id").GetGuid();

        var tokens = await Task.WhenAll(Enumerable.Range(0, 100).Select(async _ =>
        {
            var email = Api.NewEmail();
            await _client.RegisterAsync(email);
            return await _client.AccessTokenAsync(email);
        }));

        // All requests start together.
        var start = new TaskCompletionSource();
        var calls = tokens.Select(async token =>
        {
            await start.Task;
            return await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", token, new { seatIds = new[] { seat } });
        }).ToList();
        start.SetResult();
        var responses = await Task.WhenAll(calls);

        var codes = responses.GroupBy(r => r.StatusCode).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(1, codes.GetValueOrDefault(HttpStatusCode.Created));
        Assert.Equal(99, codes.GetValueOrDefault(HttpStatusCode.Conflict));
        Assert.Equal(2, codes.Count);

        // The 99 got the normal answer, not a crash.
        foreach (var refused in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
        {
            Assert.Equal("seats_unavailable", await refused.CodeAsync(HttpStatusCode.Conflict));
        }
    }

    [Fact]
    public async Task Customers_wanting_overlapping_seats_never_get_the_same_seat_twice()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seats = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray()).Select(s => s.GetProperty("id").GetGuid()).ToArray();

        var tokens = await Task.WhenAll(Enumerable.Range(0, 60).Select(async _ =>
        {
            var email = Api.NewEmail();
            await _client.RegisterAsync(email);
            return await _client.AccessTokenAsync(email);
        }));

        var start = new TaskCompletionSource();
        var calls = tokens.Select(async (token, i) =>
        {
            await start.Task;
            // Every customer asks for three neighbouring seats, in different orders, so the requests overlap.
            var wanted = new[] { seats[i % seats.Length], seats[(i + 1) % seats.Length], seats[(i + 2) % seats.Length] };
            if (i % 2 == 0)
            {
                Array.Reverse(wanted);
            }

            return (token, Response: await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", token, new { seatIds = wanted }));
        }).ToList();
        start.SetResult();
        var responses = await Task.WhenAll(calls);

        Assert.DoesNotContain(responses, r => (int)r.Response.StatusCode >= 500);
        var created = responses.Where(r => r.Response.StatusCode == HttpStatusCode.Created).ToList();
        var taken = new List<Guid>();
        foreach (var r in created)
        {
            var reservation = await r.Response.JsonAsync(HttpStatusCode.Created);
            var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{reservation.GetProperty("orderId").GetGuid()}", r.token)).JsonAsync();
            taken.AddRange(order.GetProperty("seats").EnumerateArray().Select(s => s.GetProperty("seatId").GetGuid()));
        }

        Assert.Equal(taken.Count, taken.Distinct().Count());
        Assert.NotEmpty(created);
    }
}
