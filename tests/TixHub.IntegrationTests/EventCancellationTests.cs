using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Catalog.Outbox;
using TixHub.Identity.Contracts;
using TixHub.Notifications;
using TixHub.Payments.Contracts;
using TixHub.Ticketing.Jobs;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class EventCancellationTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private sealed record Customer(Guid Id, string Email, string Token);

    private async Task<Customer> CustomerAsync()
    {
        var email = Api.NewEmail();
        var id = await _client.RegisterAsync(email);
        return new Customer(id, email, await _client.AccessTokenAsync(email));
    }

    private async Task<(string Organizer, Guid EventId, Guid[] Seats)> OnSaleAsync()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seats = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray()).Select(s => s.GetProperty("id").GetGuid()).ToArray();
        return (organizer, eventId, seats);
    }

    private async Task<Guid> ReserveAsync(Customer customer, Guid eventId, params Guid[] seats) =>
        (await (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", customer.Token, new { seatIds = seats }))
            .JsonAsync(HttpStatusCode.Created)).GetProperty("orderId").GetGuid();

    private async Task<Guid> BuyAsync(Customer customer, Guid eventId, params Guid[] seats)
    {
        var orderId = await ReserveAsync(customer, eventId, seats);
        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", customer.Token)).JsonAsync();
        return orderId;
    }

    private async Task RunAsync<T>(Func<T, Task> job) where T : notnull
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await job(scope.ServiceProvider.GetRequiredService<T>());
    }

    /// <summary>Delivers the pending messages of both outboxes, so the event reaches Ticketing and orders reach their consumers.</summary>
    private async Task DeliverAsync()
    {
        await RunAsync<OutboxJob>(j => j.RunAsync(CancellationToken.None));
        await RunAsync<TicketingJobs>(j => j.SendMessagesAsync(CancellationToken.None));
    }

    private async Task<JsonElementResult> ProgressAsync(string organizer, Guid eventId) =>
        new(await (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{eventId}/cancellation", organizer)).JsonAsync());

    private sealed record JsonElementResult(System.Text.Json.JsonElement Value);

    private int Refunds(Customer customer) =>
        factory.Gateway.Calls.Count(c => c.CustomerId == customer.Id && c.Kind == "Refund");

    [Fact]
    public async Task Cancelling_an_event_refunds_everyone_in_full_once_and_each_buyer_gets_one_email()
    {
        var (organizer, eventId, seats) = await OnSaleAsync();
        var (a, b, c) = (await CustomerAsync(), await CustomerAsync(), await CustomerAsync());
        await BuyAsync(a, eventId, seats[0]);
        await BuyAsync(a, eventId, seats[1]);
        await BuyAsync(b, eventId, seats[2]);
        var unpaid = await ReserveAsync(c, eventId, seats[3]);
        await DeliverAsync();
        await RunAsync<NotificationJobs>(j => j.SendAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/cancel", organizer)).StatusCode);

        // From now on nothing can be bought.
        Assert.NotEqual(HttpStatusCode.Created, (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations",
            (await CustomerAsync()).Token, new { seatIds = new[] { seats[4] } })).StatusCode);
        Assert.Equal("event_cancelled",
            await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{unpaid}/payment", c.Token)).CodeAsync(HttpStatusCode.Conflict));

        // The job works after the answer: deliver the event message, cancel the orders, then refund them.
        await DeliverAsync();
        await RunAsync<TicketingJobs>(j => j.ProcessEventCancellationsAsync(CancellationToken.None));
        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(1), () => RunAsync<TicketingJobs>(j => j.ContinueRefundsAsync(CancellationToken.None)));
        await DeliverAsync();
        for (var pass = 0; pass < 8 && factory.Provider.SentTo(a.Email) < 3; pass++)
        {
            await RunAsync<NotificationJobs>(j => j.SendAsync(CancellationToken.None));
        }

        Assert.Equal(2, Refunds(a));
        Assert.Equal(1, Refunds(b));
        Assert.Equal(0, Refunds(c));
        Assert.All(factory.Gateway.Calls.Where(x => x.Kind == "Refund" && (x.CustomerId == a.Id || x.CustomerId == b.Id)),
            call => Assert.Equal(80m, call.Amount)); // in full, not 90%

        var progress = (await ProgressAsync(organizer, eventId)).Value;
        Assert.Equal(3, progress.GetProperty("total").GetInt32());
        Assert.Equal(3, progress.GetProperty("refunded").GetInt32());
        Assert.Equal(0, progress.GetProperty("failed").GetInt32());
        Assert.Equal("Done", progress.GetProperty("status").GetString());

        // Two confirmation emails and one cancellation email for A, who had two orders.
        Assert.Equal(3, factory.Provider.SentTo(a.Email));
        Assert.Equal(2, factory.Provider.SentTo(b.Email));
        var sales = await (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{eventId}/sales", organizer)).JsonAsync();
        Assert.Equal(0, sales.GetProperty("ticketsSold").GetInt32());
    }

    [Fact]
    public async Task Refunds_that_keep_failing_are_listed_and_can_be_retried()
    {
        var (organizer, eventId, seats) = await OnSaleAsync();
        var buyer = await CustomerAsync();
        var orderId = await BuyAsync(buyer, eventId, seats[0]);
        factory.Gateway.ScriptRefunds(buyer.Id, Enumerable.Repeat(PaymentStatus.Failed, 5).ToArray());
        await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/cancel", organizer);
        await DeliverAsync();
        await RunAsync<TicketingJobs>(j => j.ProcessEventCancellationsAsync(CancellationToken.None));

        for (var round = 1; round <= 5; round++)
        {
            await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(round), () => RunAsync<TicketingJobs>(j => j.ContinueRefundsAsync(CancellationToken.None)));
        }

        var progress = (await ProgressAsync(organizer, eventId)).Value;
        Assert.Equal(1, progress.GetProperty("failed").GetInt32());
        var failure = Assert.Single(progress.GetProperty("failures").EnumerateArray());
        Assert.Equal(orderId, failure.GetProperty("orderId").GetGuid());

        // Another organizer cannot see or retry them.
        var other = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{eventId}/cancellation", other)).StatusCode);

        var retry = await (await _client.CallAsync(HttpMethod.Post, $"/api/my/events/{eventId}/cancellation/retry", organizer)).JsonAsync();
        Assert.Equal(1, retry.GetProperty("retried").GetInt32());
        await RunAsync<TicketingJobs>(j => j.ContinueRefundsAsync(CancellationToken.None));

        progress = (await ProgressAsync(organizer, eventId)).Value;
        Assert.Equal(1, progress.GetProperty("refunded").GetInt32());
        Assert.Equal(6, Refunds(buyer));
    }

    [Fact]
    public async Task A_payment_that_finishes_after_the_cancellation_is_refunded()
    {
        var (organizer, eventId, seats) = await OnSaleAsync();
        var buyer = await CustomerAsync();
        var orderId = await ReserveAsync(buyer, eventId, seats[0]);
        factory.Gateway.Answers[buyer.Id] = PaymentStatus.Pending;
        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", buyer.Token)).JsonAsync(HttpStatusCode.Accepted);

        await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/cancel", organizer);
        factory.Gateway.Answers[buyer.Id] = PaymentStatus.Succeeded;
        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(1), () => RunAsync<TicketingJobs>(j => j.ContinueCheckoutsAsync(CancellationToken.None)));

        var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{orderId}", buyer.Token)).JsonAsync();
        Assert.Equal("Refunded", order.GetProperty("payment").GetString());
        Assert.NotEqual("Confirmed", order.GetProperty("status").GetString());
        Assert.Equal(1, Refunds(buyer));
    }
}
