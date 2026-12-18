using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TixHub.BuildingBlocks.Messaging;
using TixHub.Catalog.Outbox;
using TixHub.Identity.Contracts;
using TixHub.Notifications;
using TixHub.Ticketing.Data;
using TixHub.Ticketing.Jobs;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class DeliveryTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private sealed record Confirmed(string Email, string Token, Guid OrderId, Guid EventId, string OrganizerToken);

    /// <summary>A customer with a paid order of <paramref name="seats"/> seats, on a new event.</summary>
    private async Task<Confirmed> ConfirmedAsync(string? organizerToken = null, Guid? eventId = null, int seats = 1, int firstSeat = 0)
    {
        organizerToken ??= (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        eventId ??= await _client.PublishedEventAsync(organizerToken, await _client.VenueAsync(organizerToken), InDays(-1));
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seatIds = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray()).Select(s => s.GetProperty("id").GetGuid())
            .Skip(firstSeat).Take(seats).ToArray();

        var email = Api.NewEmail();
        await _client.RegisterAsync(email);
        var token = await _client.AccessTokenAsync(email);
        var order = await (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", token, new { seatIds }))
            .JsonAsync(HttpStatusCode.Created);
        var orderId = order.GetProperty("orderId").GetGuid();
        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", token)).JsonAsync();
        return new Confirmed(email, token, orderId, eventId.Value, organizerToken);
    }

    private async Task RunAsync<T>(Func<T, Task> job) where T : notnull
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await job(scope.ServiceProvider.GetRequiredService<T>());
    }

    private Task DeliverMessagesAsync() => RunAsync<TicketingJobs>(j => j.SendMessagesAsync(CancellationToken.None));

    private Task SendNotificationsAsync() => RunAsync<NotificationJobs>(j => j.SendAsync(CancellationToken.None));

    private async Task<List<Notification>> NotificationsOfAsync(string email, string kind)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationsDb>().Notifications.AsNoTracking()
            .Where(n => n.Email == email && n.Dedup.StartsWith(kind)).ToListAsync();
    }

    [Fact]
    public async Task A_confirmation_email_is_sent_once_even_when_the_message_arrives_twice()
    {
        var order = await ConfirmedAsync();
        await DeliverMessagesAsync();

        // The broker delivers the same message again.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var message = await scope.ServiceProvider.GetRequiredService<TicketingDb>().Outbox.AsNoTracking()
                .Where(m => m.Payload.Contains(order.OrderId.ToString())).SingleAsync();
            await scope.ServiceProvider.GetRequiredService<IMessageTransport>()
                .PublishAsync(new Message(message.Id, message.Type, message.Payload, message.TraceId), CancellationToken.None);

            // One trace id runs from the request to the notification (NFR-12).
            Assert.NotNull(message.TraceId);
            Assert.Equal(message.TraceId, (await NotificationsOfAsync(order.Email, "OrderConfirmed")).Single().TraceId);
        }

        await SendNotificationsAsync();
        await SendNotificationsAsync();

        Assert.Single(await NotificationsOfAsync(order.Email, "OrderConfirmed"));
        Assert.Equal(1, factory.Provider.SentTo(order.Email));
    }

    [Fact]
    public async Task A_failed_send_is_tried_again_and_the_customer_gets_one_email()
    {
        var order = await ConfirmedAsync();
        await DeliverMessagesAsync();
        factory.Provider.Script(order.Email, SendOutcome.NotSent);

        await SendNotificationsAsync();
        Assert.Equal(0, factory.Provider.SentTo(order.Email));
        Assert.Equal(NotificationStatus.Pending, (await NotificationsOfAsync(order.Email, "OrderConfirmed")).Single().Status);

        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(1), SendNotificationsAsync);
        Assert.Equal(1, factory.Provider.SentTo(order.Email));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lost_answer_is_checked_with_the_provider_before_sending_again(bool providerSentIt)
    {
        var order = await ConfirmedAsync();
        await DeliverMessagesAsync();
        factory.Provider.Script(order.Email, SendOutcome.Unknown);
        factory.Provider.SendDespiteUnknown(order.Email, providerSentIt);

        await SendNotificationsAsync();
        Assert.Equal(NotificationStatus.Sending, (await NotificationsOfAsync(order.Email, "OrderConfirmed")).Single().Status);

        await factory.Clock.AtAsync(DateTimeOffset.UtcNow.AddMinutes(2), SendNotificationsAsync);

        // Either way the customer ends with exactly one email.
        Assert.Equal(1, factory.Provider.SentTo(order.Email));
        Assert.Equal(NotificationStatus.Sent, (await NotificationsOfAsync(order.Email, "OrderConfirmed")).Single().Status);
    }

    [Fact]
    public async Task A_reminder_goes_out_once_a_day_before_the_event()
    {
        var order = await ConfirmedAsync();
        await DeliverMessagesAsync();
        var startsAt = InDays(10);

        // Too early for a reminder.
        await factory.Clock.AtAsync(startsAt.AddHours(-30), () => RunAsync<NotificationJobs>(j => j.RemindAsync(CancellationToken.None)));
        Assert.Empty(await NotificationsOfAsync(order.Email, "Reminder"));

        await factory.Clock.AtAsync(startsAt.AddHours(-23), async () =>
        {
            await RunAsync<NotificationJobs>(j => j.RemindAsync(CancellationToken.None));
            await RunAsync<NotificationJobs>(j => j.RemindAsync(CancellationToken.None));
        });
        Assert.Single(await NotificationsOfAsync(order.Email, "Reminder"));
    }

    [Fact]
    public async Task A_time_change_is_announced_and_replaces_the_reminder_when_close()
    {
        var order = await ConfirmedAsync();
        await DeliverMessagesAsync();
        // The event in Catalog starts at InDays(10), which is the new time.
        var newStart = InDays(10);
        var change = new Message(Guid.NewGuid(), "EventTimeChanged", JsonSerializer.Serialize(new
        {
            eventId = order.EventId, title = "Concert", oldStartsAt = newStart.AddHours(-2), newStartsAt = newStart,
        }));

        await factory.Clock.AtAsync(newStart.AddHours(-5), async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var transport = scope.ServiceProvider.GetRequiredService<IMessageTransport>();
            await transport.PublishAsync(change, CancellationToken.None);
            await transport.PublishAsync(change, CancellationToken.None);
            await RunAsync<NotificationJobs>(j => j.RemindAsync(CancellationToken.None));
            await SendNotificationsAsync();
        });

        Assert.Single(await NotificationsOfAsync(order.Email, "TimeChanged"));
        // The change email already told the customer, so the reminder is marked as not needed.
        Assert.Equal(NotificationStatus.Skipped, (await NotificationsOfAsync(order.Email, "Reminder")).Single().Status);
        Assert.Equal(2, factory.Provider.SentTo(order.Email));
    }

    [Fact]
    public async Task Changing_the_start_of_an_event_writes_a_message_that_is_sent()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var id = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(5));

        var response = await _client.CallAsync(HttpMethod.Put, $"/api/events/{id}", organizer, new
        {
            title = "Concert", description = "An evening of music", category = "Music",
            startsAt = InDays(12), endsAt = InDays(13),
        });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TixHub.Catalog.Data.CatalogDb>();
        var message = await db.Outbox.SingleAsync(m => m.Payload.Contains(id.ToString()));
        Assert.Equal("EventTimeChanged", message.Type);
        Assert.Null(message.SentAt);

        await scope.ServiceProvider.GetRequiredService<OutboxJob>().RunAsync(CancellationToken.None);
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.Outbox.SingleAsync(m => m.Id == message.Id)).SentAt);
    }

    [Fact]
    public async Task Moving_an_event_after_sales_open_emails_only_its_buyers()
    {
        var buyer = await ConfirmedAsync();
        var elsewhere = await ConfirmedAsync();
        await DeliverMessagesAsync();

        // Same title and a start that leaves buyers more than 48 hours.
        var response = await _client.CallAsync(HttpMethod.Put, $"/api/events/{buyer.EventId}", buyer.OrganizerToken, new
        {
            title = "Concert", description = "An evening of music", category = "Music",
            startsAt = InDays(12), endsAt = InDays(13),
        });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OutboxJob>().RunAsync(CancellationToken.None);
        }

        await SendNotificationsAsync();
        Assert.Single(await NotificationsOfAsync(buyer.Email, "TimeChanged"));
        Assert.Empty(await NotificationsOfAsync(elsewhere.Email, "TimeChanged"));
    }

    [Fact]
    public async Task The_dashboard_counts_each_sale_once_and_only_for_the_organizer()
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        await ConfirmedAsync(organizer, eventId, seats: 2, firstSeat: 0);
        await ConfirmedAsync(organizer, eventId, seats: 1, firstSeat: 2);
        await DeliverMessagesAsync();

        // The same messages arrive again: nothing is counted twice.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            foreach (var m in await scope.ServiceProvider.GetRequiredService<TicketingDb>().Outbox.AsNoTracking().ToListAsync())
            {
                await scope.ServiceProvider.GetRequiredService<IMessageTransport>()
                    .PublishAsync(new Message(m.Id, m.Type, m.Payload, m.TraceId), CancellationToken.None);
            }
        }

        var sales = await (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{eventId}/sales", organizer)).JsonAsync();
        Assert.Equal(3, sales.GetProperty("ticketsSold").GetInt32());
        Assert.Equal(240m, sales.GetProperty("revenue").GetDecimal());
        var category = Assert.Single(sales.GetProperty("categories").EnumerateArray());
        Assert.Equal(3, category.GetProperty("sold").GetInt32());
        var day = Assert.Single(sales.GetProperty("days").EnumerateArray());
        Assert.Equal(240m, day.GetProperty("revenue").GetDecimal());

        var other = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{eventId}/sales", other)).StatusCode);
    }

    [Fact]
    public async Task Tickets_come_as_a_pdf_for_their_owner_only()
    {
        var order = await ConfirmedAsync(seats: 2);

        var pdf = await _client.CallAsync(HttpMethod.Get, $"/api/orders/{order.OrderId}/tickets.pdf", order.Token);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));

        var stranger = Api.NewEmail();
        await _client.RegisterAsync(stranger);
        var token = await _client.AccessTokenAsync(stranger);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.CallAsync(HttpMethod.Get, $"/api/orders/{order.OrderId}/tickets.pdf", token)).StatusCode);
    }
}
