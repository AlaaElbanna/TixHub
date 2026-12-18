using System.Net;
using System.Text.Json;
using TixHub.Identity.Contracts;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CatalogTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private async Task<string> OrganizerAsync() => (await _client.UserWithRoleAsync(Roles.Organizer)).Token;

    [Fact]
    public async Task Only_an_organizer_can_create_a_venue()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);
        var customer = await _client.AccessTokenAsync(email);

        var response = await _client.CallAsync(HttpMethod.Post, "/api/venues", customer,
            new { name = "Hall", address = "Street", city = "Cairo", capacity = 10 });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_layout_is_limited_by_capacity_and_refused_when_it_is_old()
    {
        var organizer = await OrganizerAsync();
        var venue = await _client.VenueAsync(organizer);
        var url = $"/api/venues/{venue}/layout";

        var tooBig = await _client.CallAsync(HttpMethod.Put, url, organizer, Layout(1, ("1", 101)));
        Assert.Equal("validation_failed", await tooBig.CodeAsync(HttpStatusCode.BadRequest));

        var old = await _client.CallAsync(HttpMethod.Put, url, organizer, Layout(0, ("1", 3)));
        Assert.Equal("layout_changed", await old.CodeAsync(HttpStatusCode.Conflict));

        var saved = await (await _client.CallAsync(HttpMethod.Put, url, organizer, Layout(1, ("1", 5)))).JsonAsync();
        Assert.Equal(5, saved.GetProperty("seatCount").GetInt32());
    }

    [Fact]
    public async Task Another_organizer_gets_not_found()
    {
        var owner = await OrganizerAsync();
        var other = await OrganizerAsync();
        var venue = await _client.VenueAsync(owner);
        var id = await _client.DraftEventAsync(owner, venue);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/venues/{venue}", other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.CallAsync(HttpMethod.Put, $"/api/venues/{venue}/layout", other, Layout(1, ("1", 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{id}", other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Post, $"/api/events/{id}/cancel", other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CategoriesAsync(other, id, "1")).StatusCode);
    }

    [Fact]
    public async Task Publishing_needs_every_seat_in_a_category()
    {
        var organizer = await OrganizerAsync();
        var id = await _client.DraftEventAsync(organizer, await _client.VenueAsync(organizer));
        Assert.Equal(HttpStatusCode.NoContent, (await _client.CategoriesAsync(organizer, id, "1")).StatusCode);

        var response = await _client.CallAsync(HttpMethod.Post, $"/api/events/{id}/publish", organizer,
            new { salesOpenAt = InDays(1) });

        Assert.Equal("seats_not_covered", await response.CodeAsync(HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_visitor_browses_a_published_event_with_its_current_price()
    {
        var organizer = await OrganizerAsync();
        var city = $"City-{Guid.NewGuid():N}";
        var id = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer, city), InDays(1));

        var list = await (await _client.CallAsync(HttpMethod.Get, $"/api/events?city={city}&category=Music")).JsonAsync();
        Assert.Equal(id, list.GetProperty("events")[0].GetProperty("id").GetGuid());

        var details = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}")).JsonAsync();
        Assert.Equal(80m, details.GetProperty("categories")[0].GetProperty("currentPrice").GetDecimal());
        Assert.False(details.GetProperty("salesOpen").GetBoolean());

        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}/seat-map")).JsonAsync();
        var rows = map.GetProperty("sections")[0].GetProperty("rows");
        Assert.Equal(3, rows[0].GetProperty("seats").GetArrayLength());
        Assert.Equal(4, rows[1].GetProperty("seats").GetArrayLength());

        var tooMany = await _client.CallAsync(HttpMethod.Get, "/api/events?pageSize=51");
        Assert.Equal("validation_failed", await tooMany.CodeAsync(HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task A_cached_event_disappears_when_it_is_cancelled()
    {
        var organizer = await OrganizerAsync();
        var id = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(1));
        await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}")).JsonAsync();
        await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}/seat-map")).JsonAsync();

        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.CallAsync(HttpMethod.Post, $"/api/events/{id}/cancel", organizer)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}/seat-map")).StatusCode);
    }

    [Fact]
    public async Task A_published_event_blocks_a_new_row_but_not_more_seats_in_a_row()
    {
        var organizer = await OrganizerAsync();
        var venue = await _client.VenueAsync(organizer);
        var id = await _client.PublishedEventAsync(organizer, venue, InDays(1));
        await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}/seat-map")).JsonAsync();
        var url = $"/api/venues/{venue}/layout";

        var newRow = await _client.CallAsync(HttpMethod.Put, url, organizer, Layout(1, ("1", 3), ("2", 4), ("3", 2)));
        Assert.Equal("layout_breaks_published_event", await newRow.CodeAsync(HttpStatusCode.Conflict));

        await (await _client.CallAsync(HttpMethod.Put, url, organizer, Layout(1, ("1", 6), ("2", 4)))).JsonAsync();
        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}/seat-map")).JsonAsync();
        Assert.Equal(6, map.GetProperty("sections")[0].GetProperty("rows")[0].GetProperty("seats").GetArrayLength());
    }

    [Fact]
    public async Task The_job_opens_sales_and_later_completes_the_event()
    {
        var organizer = await OrganizerAsync();
        var venue = await _client.VenueAsync(organizer);
        var id = await _client.PublishedEventAsync(organizer, venue, InDays(1));
        async Task<string> StateAsync() => (await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}")).JsonAsync())
            .GetProperty("state").GetString()!;

        await factory.RunEventTimesJobAsync();
        Assert.Equal("Published", await StateAsync());

        await factory.Clock.AtAsync(InDays(1).AddMinutes(1), () => factory.RunEventTimesJobAsync());
        Assert.Equal("OnSale", await StateAsync());

        var locked = await _client.CategoriesAsync(organizer, id, "1", "2");
        Assert.Equal("event_state_invalid", await locked.CodeAsync(HttpStatusCode.Conflict));
        var layout = await _client.CallAsync(HttpMethod.Put, $"/api/venues/{venue}/layout", organizer, Layout(1, ("1", 3)));
        Assert.Equal("venue_has_open_sales", await layout.CodeAsync(HttpStatusCode.Conflict));

        await factory.Clock.AtAsync(InDays(11).AddMinutes(1), () => factory.RunEventTimesJobAsync());
        Assert.Equal("Completed", await StateAsync());
    }

    private Task<HttpResponseMessage> EditAsync(Guid id, string token, string title, DateTimeOffset startsAt) =>
        _client.CallAsync(HttpMethod.Put, $"/api/events/{id}", token, new
        {
            title, description = "An evening of music", category = "Music",
            startsAt, endsAt = startsAt.AddDays(1),
        });

    [Fact]
    public async Task After_sales_open_the_details_and_a_far_enough_start_can_change()
    {
        var organizer = await OrganizerAsync();
        var id = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        await factory.RunEventTimesJobAsync();
        async Task<JsonElement> ReadAsync() => await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{id}")).JsonAsync();
        Assert.Equal("OnSale", (await ReadAsync()).GetProperty("state").GetString());

        // The same start, so no notice is needed.
        Assert.Equal(HttpStatusCode.NoContent, (await EditAsync(id, organizer, "Renamed", InDays(10))).StatusCode);
        Assert.Equal("Renamed", (await ReadAsync()).GetProperty("title").GetString());

        // A new start less than 48 hours away would take the right to cancel away from buyers.
        var tooSoon = await EditAsync(id, organizer, "Renamed", DateTimeOffset.UtcNow.AddHours(30));
        Assert.Equal("validation_failed", await tooSoon.CodeAsync(HttpStatusCode.BadRequest));

        Assert.Equal(HttpStatusCode.NoContent, (await EditAsync(id, organizer, "Renamed", InDays(5))).StatusCode);

        // Prices, categories and seats stay locked.
        var locked = await _client.CategoriesAsync(organizer, id, "1", "2");
        Assert.Equal("event_state_invalid", await locked.CodeAsync(HttpStatusCode.Conflict));

        // Only the organizer who owns the event may edit it.
        var other = await OrganizerAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await EditAsync(id, other, "Mine", InDays(5))).StatusCode);

        // A cancelled event is closed to edits.
        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.CallAsync(HttpMethod.Post, $"/api/events/{id}/cancel", organizer)).StatusCode);
        var cancelled = await EditAsync(id, organizer, "Late", InDays(5));
        Assert.Equal("event_state_invalid", await cancelled.CodeAsync(HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task An_organizer_assigns_gate_staff_by_email()
    {
        var organizer = await OrganizerAsync();
        var id = await _client.DraftEventAsync(organizer, await _client.VenueAsync(organizer));
        var (_, gateEmail) = await _client.UserWithRoleAsync(Roles.GateStaff);
        var customerEmail = Api.NewEmail();
        await _client.RegisterAsync(customerEmail);
        var url = $"/api/events/{id}/gate-staff";

        foreach (var email in new[] { customerEmail, Api.NewEmail() })
        {
            var refused = await _client.CallAsync(HttpMethod.Post, url, organizer, new { email });
            Assert.Equal("gate_staff_not_found", await refused.CodeAsync(HttpStatusCode.NotFound));
        }

        for (var i = 0; i < 2; i++)
        {
            var assigned = await _client.CallAsync(HttpMethod.Post, url, organizer, new { email = gateEmail });
            Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
        }

        var list = await (await _client.CallAsync(HttpMethod.Get, url, organizer)).JsonAsync();
        var only = Assert.Single(list.GetProperty("gateStaff").EnumerateArray());
        var userId = only.GetProperty("userId").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await _client.CallAsync(HttpMethod.Delete, $"{url}/{userId}", organizer)).StatusCode);
        list = await (await _client.CallAsync(HttpMethod.Get, url, organizer)).JsonAsync();
        Assert.Empty(list.GetProperty("gateStaff").EnumerateArray());
    }
}
