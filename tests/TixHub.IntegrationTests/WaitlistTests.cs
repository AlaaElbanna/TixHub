using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Identity.Contracts;
using TixHub.Ticketing.Jobs;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class WaitlistTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private sealed record Customer(Guid Id, string Token);

    private async Task<Customer> CustomerAsync()
    {
        var email = Api.NewEmail();
        var id = await _client.RegisterAsync(email);
        return new Customer(id, await _client.AccessTokenAsync(email));
    }

    /// <summary>A sold-out event of 7 seats. <c>Held[i]</c> is the reservation of seat i, so one seat at a time can be given back.</summary>
    private sealed record SoldOut(Guid EventId, Customer Holder, Guid[] Seats, Guid[] Held);

    private async Task<SoldOut> SoldOutEventAsync()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seats = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray()).Select(s => s.GetProperty("id").GetGuid()).ToArray();

        // One customer holds six seats and another one holds the seventh: nothing is left.
        var holder = await CustomerAsync();
        var other = await CustomerAsync();
        var held = new List<Guid>();
        for (var i = 0; i < seats.Length; i++)
        {
            var who = i < 6 ? holder : other;
            held.Add((await (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", who.Token,
                new { seatIds = new[] { seats[i] } })).JsonAsync(HttpStatusCode.Created)).GetProperty("orderId").GetGuid());
        }

        return new SoldOut(eventId, holder, seats, held.ToArray());
    }

    private Task<HttpResponseMessage> JoinAsync(Customer customer, Guid eventId, int seats, bool acceptFewer = false) =>
        _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/waitlist", customer.Token, new { seats, acceptFewer });

    private async Task<System.Text.Json.JsonElement> StatusAsync(Customer customer, Guid eventId) =>
        await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/waitlist", customer.Token)).JsonAsync();

    private async Task GiveBackOneByOneAsync(SoldOut e, params int[] seatIndexes)
    {
        foreach (var i in seatIndexes)
        {
            Assert.Equal(HttpStatusCode.NoContent,
                (await _client.CallAsync(HttpMethod.Delete, $"/api/reservations/{e.Held[i]}", e.Holder.Token)).StatusCode);
        }
    }

    private async Task WaitlistJobAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TicketingJobs>().ProcessWaitlistsAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Joining_needs_a_sold_out_event_and_only_once()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var open = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var customer = await CustomerAsync();
        Assert.Equal("event_not_sold_out", await (await JoinAsync(customer, open, 1)).CodeAsync(HttpStatusCode.Conflict));

        var e = await SoldOutEventAsync();
        Assert.Equal("Waiting", (await (await JoinAsync(customer, e.EventId, 2, acceptFewer: true)).JsonAsync(HttpStatusCode.Created))
            .GetProperty("status").GetString());
        Assert.Equal("already_on_waitlist", await (await JoinAsync(customer, e.EventId, 1)).CodeAsync(HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.BadRequest, (await JoinAsync(await CustomerAsync(), e.EventId, 7)).StatusCode);
    }

    [Fact]
    public async Task A_freed_seat_goes_to_the_first_in_line_and_is_held_for_them_for_15_minutes()
    {
        var e = await SoldOutEventAsync();
        var (first, second) = (await CustomerAsync(), await CustomerAsync());
        await JoinAsync(first, e.EventId, 1);
        await JoinAsync(second, e.EventId, 1);
        Assert.Equal(2, (await StatusAsync(second, e.EventId)).GetProperty("position").GetInt32());

        await GiveBackOneByOneAsync(e, 0);

        var offer = await StatusAsync(first, e.EventId);
        Assert.Equal("Offered", offer.GetProperty("status").GetString());
        Assert.Equal("Waiting", (await StatusAsync(second, e.EventId)).GetProperty("status").GetString());

        var orderId = offer.GetProperty("offerOrderId").GetGuid();
        var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{orderId}", first.Token)).JsonAsync();
        Assert.Equal("PendingPayment", order.GetProperty("status").GetString());
        var left = order.GetProperty("expiresAt").GetDateTimeOffset() - order.GetProperty("serverTime").GetDateTimeOffset();
        Assert.InRange(left.TotalMinutes, 14.5, 15.1);

        // Nobody else can take the seat, and the first customer can pay for it.
        var stranger = await CustomerAsync();
        Assert.Equal("seats_unavailable", await (await _client.CallAsync(HttpMethod.Post, $"/api/events/{e.EventId}/reservations",
            stranger.Token, new { seatIds = new[] { e.Seats[0] } })).CodeAsync(HttpStatusCode.Conflict));
        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", first.Token)).JsonAsync();
        Assert.Equal("Fulfilled", (await StatusAsync(first, e.EventId)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Someone_who_cannot_be_served_yet_keeps_their_place_while_the_next_is_served()
    {
        var e = await SoldOutEventAsync();
        var (wantsTwo, wantsOne) = (await CustomerAsync(), await CustomerAsync());
        await JoinAsync(wantsTwo, e.EventId, 2);
        await JoinAsync(wantsOne, e.EventId, 1);

        await GiveBackOneByOneAsync(e, 0);
        Assert.Equal("Waiting", (await StatusAsync(wantsTwo, e.EventId)).GetProperty("status").GetString());
        Assert.Equal("Offered", (await StatusAsync(wantsOne, e.EventId)).GetProperty("status").GetString());

        await GiveBackOneByOneAsync(e, 1, 2);
        var offer = await StatusAsync(wantsTwo, e.EventId);
        Assert.Equal("Offered", offer.GetProperty("status").GetString());
        var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{offer.GetProperty("offerOrderId").GetGuid()}", wantsTwo.Token)).JsonAsync();
        Assert.Equal(2, order.GetProperty("seats").GetArrayLength());
    }

    [Fact]
    public async Task A_customer_who_accepts_fewer_is_offered_what_is_free_and_keeps_their_place_for_the_rest()
    {
        var e = await SoldOutEventAsync();
        var wantsThree = await CustomerAsync();
        await JoinAsync(wantsThree, e.EventId, 3, acceptFewer: true);

        await GiveBackOneByOneAsync(e, 0);
        var offer = await StatusAsync(wantsThree, e.EventId);
        Assert.Equal("Offered", offer.GetProperty("status").GetString());
        var orderId = offer.GetProperty("offerOrderId").GetGuid();
        Assert.Equal(1, (await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{orderId}", wantsThree.Token)).JsonAsync())
            .GetProperty("seats").GetArrayLength());

        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", wantsThree.Token)).JsonAsync();

        var after = await StatusAsync(wantsThree, e.EventId);
        Assert.Equal("Waiting", after.GetProperty("status").GetString());
        Assert.Equal(2, after.GetProperty("seats").GetInt32());
        Assert.Equal(1, after.GetProperty("position").GetInt32());
    }

    [Fact]
    public async Task An_offer_that_is_not_used_moves_to_the_next_customer()
    {
        var e = await SoldOutEventAsync();
        var (first, second) = (await CustomerAsync(), await CustomerAsync());
        await JoinAsync(first, e.EventId, 1);
        await JoinAsync(second, e.EventId, 1);
        await GiveBackOneByOneAsync(e, 0);

        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(16), WaitlistJobAsync);

        Assert.Equal("Expired", (await StatusAsync(first, e.EventId)).GetProperty("status").GetString());
        Assert.Equal("Offered", (await StatusAsync(second, e.EventId)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Leaving_gives_an_offer_to_the_next_in_line()
    {
        var e = await SoldOutEventAsync();
        var (first, second) = (await CustomerAsync(), await CustomerAsync());
        await JoinAsync(first, e.EventId, 1);
        await JoinAsync(second, e.EventId, 1);
        await GiveBackOneByOneAsync(e, 0);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.CallAsync(HttpMethod.Delete, $"/api/events/{e.EventId}/waitlist", first.Token)).StatusCode);

        Assert.Equal("Left", (await StatusAsync(first, e.EventId)).GetProperty("status").GetString());
        Assert.Equal("Offered", (await StatusAsync(second, e.EventId)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Delete, $"/api/events/{e.EventId}/waitlist", first.Token)).StatusCode);
    }
}
