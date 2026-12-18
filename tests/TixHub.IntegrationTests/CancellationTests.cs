using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Identity.Contracts;
using TixHub.Payments.Contracts;
using TixHub.Ticketing.Domain;
using TixHub.Ticketing.Jobs;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CancellationTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private sealed record Buyer(Guid Id, string Email, string Token, Guid OrderId, Guid EventId, Guid SeatId, string OrganizerToken);

    /// <summary>A customer with a paid order of one seat (80.00) on a new event that starts in 10 days.</summary>
    private async Task<Buyer> PaidAsync()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seat = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray()).First().GetProperty("id").GetGuid();

        var email = Api.NewEmail();
        var id = await _client.RegisterAsync(email);
        var token = await _client.AccessTokenAsync(email);
        var order = await (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", token, new { seatIds = new[] { seat } }))
            .JsonAsync(HttpStatusCode.Created);
        var orderId = order.GetProperty("orderId").GetGuid();
        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", token)).JsonAsync();
        return new Buyer(id, email, token, orderId, eventId, seat, organizer);
    }

    private Task<HttpResponseMessage> CancelAsync(Buyer buyer) =>
        _client.CallAsync(HttpMethod.Post, $"/api/orders/{buyer.OrderId}/cancellation", buyer.Token);

    private async Task RunRefundJobAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TicketingJobs>().ContinueRefundsAsync(CancellationToken.None);
    }

    private List<(Guid RequestId, Guid CustomerId, string Kind, decimal Amount)> Refunds(Buyer buyer) =>
        factory.Gateway.Calls.Where(c => c.CustomerId == buyer.Id && c.Kind == "Refund").ToList();

    [Fact]
    public async Task Cancelling_returns_ninety_percent_once_and_frees_the_seat_and_the_tickets()
    {
        var buyer = await PaidAsync();

        var outcome = await (await CancelAsync(buyer)).JsonAsync();
        Assert.Equal("Cancelled", outcome.GetProperty("status").GetString());
        Assert.Equal(72m, outcome.GetProperty("refundAmount").GetDecimal());
        Assert.Equal("Succeeded", outcome.GetProperty("refundStatus").GetString());

        // A second request cannot refund again.
        Assert.Equal("order_state_invalid", await (await CancelAsync(buyer)).CodeAsync(HttpStatusCode.Conflict));
        var refund = Assert.Single(Refunds(buyer));
        Assert.Equal(72m, refund.Amount);

        var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{buyer.OrderId}", buyer.Token)).JsonAsync();
        Assert.Equal("Cancelled", order.GetProperty("status").GetString());
        Assert.Equal(72m, order.GetProperty("refundAmount").GetDecimal());

        // The tickets no longer count, and the seat can be bought by someone else.
        var tickets = (await (await _client.CallAsync(HttpMethod.Get, "/api/tickets", buyer.Token)).JsonAsync()).GetProperty("tickets");
        Assert.Equal(0, tickets.GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict,
            (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{buyer.OrderId}/tickets.pdf", buyer.Token)).StatusCode);
        var other = Api.NewEmail();
        await _client.RegisterAsync(other);
        var reserved = await _client.CallAsync(HttpMethod.Post, $"/api/events/{buyer.EventId}/reservations",
            await _client.AccessTokenAsync(other), new { seatIds = new[] { buyer.SeatId } });
        Assert.Equal(HttpStatusCode.Created, reserved.StatusCode);
    }

    [Fact]
    public async Task Two_cancellations_at_once_refund_once()
    {
        var buyer = await PaidAsync();

        var responses = await Task.WhenAll(CancelAsync(buyer), CancelAsync(buyer), CancelAsync(buyer));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(Refunds(buyer));
    }

    [Fact]
    public async Task Cancelling_is_refused_within_48_hours_and_the_message_names_the_deadline()
    {
        var buyer = await PaidAsync();
        HttpResponseMessage? response = null;

        await factory.Clock.AtAsync(InDays(10).AddHours(-47), async () => response = await CancelAsync(buyer));

        var problem = await response!.ProblemAsync();
        Assert.Equal("cancellation_window_closed", problem.GetProperty("code").GetString());
        Assert.Contains(InDays(10).AddHours(-48).UtcDateTime.ToString("yyyy-MM-dd HH:mm"), problem.GetProperty("title").GetString());
        Assert.Empty(Refunds(buyer));
        var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{buyer.OrderId}", buyer.Token)).JsonAsync();
        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_refused_refund_is_tried_again_with_a_new_request_id()
    {
        var buyer = await PaidAsync();
        factory.Gateway.ScriptRefunds(buyer.Id, PaymentStatus.Failed);

        var outcome = await (await CancelAsync(buyer)).JsonAsync();
        Assert.Equal("Pending", outcome.GetProperty("refundStatus").GetString());

        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(1), RunRefundJobAsync);

        var calls = Refunds(buyer);
        Assert.Equal(2, calls.Count);
        Assert.NotEqual(calls[0].RequestId, calls[1].RequestId);
        var order = await (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{buyer.OrderId}", buyer.Token)).JsonAsync();
        Assert.Equal("Succeeded", order.GetProperty("refundStatus").GetString());
    }

    [Fact]
    public async Task A_silent_gateway_is_asked_again_with_the_same_refund_request_id()
    {
        var buyer = await PaidAsync();
        factory.Gateway.ScriptRefunds(buyer.Id, PaymentStatus.Pending);

        var outcome = await (await CancelAsync(buyer)).JsonAsync();
        Assert.Equal("Pending", outcome.GetProperty("refundStatus").GetString());

        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(1), RunRefundJobAsync);

        var calls = Refunds(buyer);
        Assert.Equal(2, calls.Count);
        Assert.Equal(calls[0].RequestId, calls[1].RequestId);
    }

    [Fact]
    public async Task The_cancelled_sale_leaves_the_dashboard_and_the_customer_is_told()
    {
        var buyer = await PaidAsync();
        await using (var first = factory.Services.CreateAsyncScope())
        {
            // The confirmation goes out before the customer cancels.
            await first.ServiceProvider.GetRequiredService<TicketingJobs>().SendMessagesAsync(CancellationToken.None);
        }

        await (await CancelAsync(buyer)).JsonAsync();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TicketingJobs>().SendMessagesAsync(CancellationToken.None);
            // Other tests leave notifications waiting, and a pass sends only a batch of them.
            for (var pass = 0; pass < 8 && factory.Provider.SentTo(buyer.Email) < 2; pass++)
            {
                await scope.ServiceProvider.GetRequiredService<TixHub.Notifications.NotificationJobs>().SendAsync(CancellationToken.None);
            }
        }

        var sales = await (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{buyer.EventId}/sales", buyer.OrganizerToken)).JsonAsync();
        Assert.Equal(0, sales.GetProperty("ticketsSold").GetInt32());
        Assert.Equal(0m, sales.GetProperty("revenue").GetDecimal());
        Assert.Equal(2, factory.Provider.SentTo(buyer.Email)); // the confirmation and the cancellation
    }

    [Theory]
    [InlineData("250.00", "225.00")]
    [InlineData("100.55", "90.49")]
    [InlineData("0.01", "0.00")]
    public void The_refund_is_ninety_percent_rounded_down_to_the_cent(string total, string expected) =>
        Assert.Equal(decimal.Parse(expected), Refund.CustomerShare(decimal.Parse(total)));
}
