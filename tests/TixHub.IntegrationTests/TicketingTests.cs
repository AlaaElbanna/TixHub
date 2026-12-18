using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Identity.Contracts;
using TixHub.Payments.Contracts;
using TixHub.Ticketing.Jobs;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class TicketingTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private sealed record Customer(Guid Id, string Token);

    private async Task<Customer> CustomerAsync()
    {
        var email = Api.NewEmail();
        var id = await _client.RegisterAsync(email);
        return new Customer(id, await _client.AccessTokenAsync(email));
    }

    /// <summary>An event with sales open, and its seven seats.</summary>
    private async Task<(Guid EventId, Guid[] Seats)> OnSaleAsync()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var id = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        return (id, (await SeatsAsync(id)).Select(s => s.Id).ToArray());
    }

    private async Task<List<(Guid Id, bool Available)>> SeatsAsync(Guid eventId)
    {
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        return map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray())
            .Select(s => (s.GetProperty("id").GetGuid(), s.GetProperty("available").GetBoolean()))
            .ToList();
    }

    private Task<HttpResponseMessage> ReserveAsync(Customer customer, Guid eventId, params Guid[] seatIds) =>
        _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", customer.Token, new { seatIds });

    private async Task<Guid> ReservedAsync(Customer customer, Guid eventId, params Guid[] seatIds) =>
        (await (await ReserveAsync(customer, eventId, seatIds)).JsonAsync(HttpStatusCode.Created))
            .GetProperty("orderId").GetGuid();

    private Task<HttpResponseMessage> PayAsync(Customer customer, Guid orderId) =>
        _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", customer.Token);

    private async Task<JsonElement> OrderAsync(Customer customer, Guid orderId) =>
        await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{orderId}", customer.Token)).JsonAsync();

    private int Calls(Customer customer, string kind) =>
        factory.Gateway.Calls.Count(c => c.CustomerId == customer.Id && c.Kind == kind);

    private async Task RunAsync(Func<TicketingJobs, Task> job)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await job(scope.ServiceProvider.GetRequiredService<TicketingJobs>());
    }

    [Fact]
    public async Task A_hundred_customers_want_one_seat_and_one_gets_it()
    {
        var (eventId, seats) = await OnSaleAsync();
        var customers = new List<Customer>();
        for (var i = 0; i < 100; i++)
        {
            customers.Add(await CustomerAsync());
        }

        var responses = await Task.WhenAll(customers.Select(c => ReserveAsync(c, eventId, seats[0])));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(99, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task One_customer_cannot_pass_six_seats_with_requests_at_once()
    {
        var (eventId, seats) = await OnSaleAsync();
        var customer = await CustomerAsync();

        var responses = await Task.WhenAll(
            ReserveAsync(customer, eventId, seats[0], seats[1], seats[2]),
            ReserveAsync(customer, eventId, seats[3], seats[4], seats[5]),
            ReserveAsync(customer, eventId, seats[6]));

        var orders = (await (await _client.CallAsync(HttpMethod.Get, "/api/orders", customer.Token)).JsonAsync())
            .GetProperty("orders").EnumerateArray().ToList();
        var held = orders.Sum(o => o.GetProperty("seats").GetArrayLength());
        Assert.InRange(held, 1, 6);
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_reservation_takes_all_its_seats_or_none()
    {
        var (eventId, seats) = await OnSaleAsync();
        await ReservedAsync(await CustomerAsync(), eventId, seats[0]);

        var response = await ReserveAsync(await CustomerAsync(), eventId, seats[0], seats[1]);

        var problem = await response.ProblemAsync();
        Assert.Equal("seats_unavailable", problem.GetProperty("code").GetString());
        var named = Assert.Single(problem.GetProperty("details").GetProperty("seats").EnumerateArray());
        Assert.Equal(seats[0], named.GetProperty("seatId").GetGuid());
        // Nothing was reserved: another customer can still have the second seat.
        await ReservedAsync(await CustomerAsync(), eventId, seats[1]);
    }

    [Fact]
    public async Task Payment_confirms_the_order_issues_tickets_and_charges_once()
    {
        var (eventId, seats) = await OnSaleAsync();
        var customer = await CustomerAsync();
        var orderId = await ReservedAsync(customer, eventId, seats[0], seats[1]);

        var paid = await (await PayAsync(customer, orderId)).JsonAsync();
        Assert.Equal("Completed", paid.GetProperty("status").GetString());
        await (await PayAsync(customer, orderId)).JsonAsync();
        Assert.Equal(1, Calls(customer, "Charge"));

        var order = await OrderAsync(customer, orderId);
        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
        Assert.Equal(160m, order.GetProperty("total").GetDecimal());

        var tickets = (await (await _client.CallAsync(HttpMethod.Get, "/api/tickets", customer.Token)).JsonAsync())
            .GetProperty("tickets").EnumerateArray().ToList();
        Assert.Equal(2, tickets.Count);
        Assert.NotEqual(tickets[0].GetProperty("code").GetString(), tickets[1].GetProperty("code").GetString());
        var qr = await _client.CallAsync(HttpMethod.Get, $"/api/tickets/{tickets[0].GetProperty("id").GetGuid()}/qr", customer.Token);
        Assert.Equal("image/png", qr.Content.Headers.ContentType?.MediaType);

        var other = await CustomerAsync();
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{orderId}", other.Token)).StatusCode);

        await RunAsync(j => j.SendMessagesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_declined_payment_can_be_tried_again()
    {
        var (eventId, seats) = await OnSaleAsync();
        var customer = await CustomerAsync();
        var orderId = await ReservedAsync(customer, eventId, seats[0]);
        factory.Gateway.Answers[customer.Id] = PaymentStatus.Failed;

        Assert.Equal("payment_failed", await (await PayAsync(customer, orderId)).CodeAsync(HttpStatusCode.Conflict));
        Assert.Equal("PendingPayment", (await OrderAsync(customer, orderId)).GetProperty("status").GetString());

        factory.Gateway.Answers[customer.Id] = PaymentStatus.Succeeded;
        await (await PayAsync(customer, orderId)).JsonAsync();
        Assert.Equal("Confirmed", (await OrderAsync(customer, orderId)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_silent_gateway_is_asked_again_with_the_same_request_id()
    {
        var (eventId, seats) = await OnSaleAsync();
        var customer = await CustomerAsync();
        var orderId = await ReservedAsync(customer, eventId, seats[0]);
        factory.Gateway.Answers[customer.Id] = PaymentStatus.Pending;

        await (await PayAsync(customer, orderId)).JsonAsync(HttpStatusCode.Accepted);
        factory.Gateway.Answers[customer.Id] = PaymentStatus.Succeeded;
        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(1),
            () => RunAsync(j => j.ContinueCheckoutsAsync(CancellationToken.None)));

        Assert.Equal("Confirmed", (await OrderAsync(customer, orderId)).GetProperty("status").GetString());
        Assert.Single(factory.Gateway.Calls.Where(c => c.CustomerId == customer.Id).Select(c => c.RequestId).Distinct());
    }

    [Fact]
    public async Task A_late_payment_for_seats_that_are_gone_is_refunded()
    {
        var (eventId, seats) = await OnSaleAsync();
        var late = await CustomerAsync();
        var orderId = await ReservedAsync(late, eventId, seats[0]);
        factory.Gateway.Answers[late.Id] = PaymentStatus.Pending;
        await (await PayAsync(late, orderId)).JsonAsync(HttpStatusCode.Accepted);

        // Eleven minutes later someone else takes the seat, and only then the gateway answers.
        var later = DateTimeOffset.UtcNow.AddMinutes(11);
        var other = await CustomerAsync();
        await factory.Clock.AtAsync(later, async () => await ReservedAsync(other, eventId, seats[0]));
        factory.Gateway.Answers[late.Id] = PaymentStatus.Succeeded;
        await factory.Clock.AtAsync(later, () => RunAsync(j => j.ContinueCheckoutsAsync(CancellationToken.None)));

        var order = await OrderAsync(late, orderId);
        Assert.Equal("Refunded", order.GetProperty("payment").GetString());
        Assert.Equal("Expired", order.GetProperty("status").GetString());
        Assert.Equal(1, Calls(late, "Refund"));
    }

    [Fact]
    public async Task Ended_and_released_reservations_free_their_seats()
    {
        var (eventId, seats) = await OnSaleAsync();
        var customer = await CustomerAsync();
        var expiring = await ReservedAsync(customer, eventId, seats[0]);
        var released = await ReservedAsync(customer, eventId, seats[1]);

        var response = await _client.CallAsync(HttpMethod.Delete, $"/api/reservations/{released}", customer.Token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(11),
            () => RunAsync(j => j.ExpireReservationsAsync(CancellationToken.None)));

        Assert.Equal("Expired", (await OrderAsync(customer, expiring)).GetProperty("status").GetString());
        Assert.Equal("reservation_expired", await (await PayAsync(customer, expiring)).CodeAsync(HttpStatusCode.Conflict));
        await ReservedAsync(await CustomerAsync(), eventId, seats[0], seats[1]);
    }
}
