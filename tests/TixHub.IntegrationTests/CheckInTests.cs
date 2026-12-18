using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Identity.Contracts;
using TixHub.Ticketing.Data;
using static TixHub.IntegrationTests.CatalogApi;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CheckInTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private sealed record Setup(Guid EventId, string Organizer, string Staff, string Customer, string[] Codes, Guid OrderId);

    /// <summary>An event that starts in 10 days with a gate staff member assigned and a customer holding paid tickets.</summary>
    private async Task<Setup> SetupAsync(int seats = 2, bool assign = true)
    {
        var organizer = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        var eventId = await _client.PublishedEventAsync(organizer, await _client.VenueAsync(organizer), InDays(-1));
        var (staff, staffEmail) = await _client.UserWithRoleAsync(Roles.GateStaff);
        if (assign)
        {
            var assigned = await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/gate-staff", organizer, new { email = staffEmail });
            Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
        }

        var map = await (await _client.CallAsync(HttpMethod.Get, $"/api/events/{eventId}/seat-map")).JsonAsync();
        var seatIds = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("seats").EnumerateArray()).Select(s => s.GetProperty("id").GetGuid()).Take(seats).ToArray();
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);
        var customer = await _client.AccessTokenAsync(email);
        var order = await (await _client.CallAsync(HttpMethod.Post, $"/api/events/{eventId}/reservations", customer, new { seatIds }))
            .JsonAsync(HttpStatusCode.Created);
        var orderId = order.GetProperty("orderId").GetGuid();
        await (await _client.CallAsync(HttpMethod.Post, $"/api/orders/{orderId}/payment", customer)).JsonAsync();

        var tickets = await (await _client.CallAsync(HttpMethod.Get, "/api/tickets", customer)).JsonAsync();
        var codes = tickets.GetProperty("tickets").EnumerateArray()
            .Where(t => t.GetProperty("orderId").GetGuid() == orderId).Select(t => t.GetProperty("code").GetString()!).ToArray();
        Assert.Equal(seats, codes.Length);
        return new Setup(eventId, organizer, staff, customer, codes, orderId);
    }

    private static DateTimeOffset GateTime => InDays(10).AddHours(-1);

    private Task<HttpResponseMessage> ScanAsync(Setup s, string? code, string gate = "Gate A", string? token = null) =>
        _client.CallAsync(HttpMethod.Post, $"/api/events/{s.EventId}/check-ins", token ?? s.Staff, new { code, gate });

    private async Task<HttpResponseMessage> ScanAtGateTimeAsync(Setup s, string? code, string gate = "Gate A", string? token = null)
    {
        HttpResponseMessage? response = null;
        await factory.Clock.AtAsync(GateTime, async () => response = await ScanAsync(s, code, gate, token));
        return response!;
    }

    private async Task<List<TicketScanRow>> ScansAsync(Guid eventId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var scans = await scope.ServiceProvider.GetRequiredService<TicketingDb>().TicketScans.AsNoTracking()
            .Where(x => x.EventId == eventId).OrderBy(x => x.Id).ToListAsync();
        return scans.Select(x => new TicketScanRow(x.Result.ToString(), x.Reason, x.Gate, x.StaffId)).ToList();
    }

    private sealed record TicketScanRow(string Result, string? Reason, string Gate, Guid StaffId);

    [Fact]
    public async Task A_ticket_is_admitted_once_and_the_second_scan_names_the_first()
    {
        var s = await SetupAsync();

        var first = await (await ScanAtGateTimeAsync(s, s.Codes[0], "North")).JsonAsync();
        Assert.Equal("North", first.GetProperty("gate").GetString());

        var second = await ScanAtGateTimeAsync(s, s.Codes[0], "South");
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = await second.ProblemAsync();
        Assert.Equal("ticket_already_used", problem.GetProperty("code").GetString());
        var details = problem.GetProperty("details");
        Assert.Equal("North", details.GetProperty("firstGate").GetString());
        Assert.NotEqual(JsonValueKind.Null, details.GetProperty("firstScanAt").ValueKind);

        // The other ticket of the order is still good.
        Assert.Equal(HttpStatusCode.OK, (await ScanAtGateTimeAsync(s, s.Codes[1])).StatusCode);

        // Every attempt is recorded with its gate and staff member.
        var scans = await ScansAsync(s.EventId);
        Assert.Equal(["Admitted", "Admitted", "Rejected"], scans.Select(x => x.Result).Order());
        Assert.Equal(["Gate A", "North", "South"], scans.Select(x => x.Gate).Order());
        Assert.Equal("ticket_already_used", scans.Single(x => x.Result == "Rejected").Reason);
    }

    [Fact]
    public async Task Two_gates_scanning_one_ticket_at_the_same_moment_admit_it_once()
    {
        var s = await SetupAsync(seats: 1);

        var responses = new List<HttpResponseMessage>();
        await factory.Clock.AtAsync(GateTime, async () =>
        {
            responses.AddRange(await Task.WhenAll(Enumerable.Range(0, 12).Select(i => ScanAsync(s, s.Codes[0], $"Gate {i}"))));
        });

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        foreach (var rejected in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
        {
            Assert.Equal("ticket_already_used", await rejected.CodeAsync(HttpStatusCode.Conflict));
        }

        Assert.Equal(1, (await ScansAsync(s.EventId)).Count(x => x.Result == "Admitted"));
    }

    [Fact]
    public async Task Tickets_that_cannot_enter_are_refused_with_the_reason()
    {
        var s = await SetupAsync();
        var other = await SetupAsync();

        var unknown = await ScanAtGateTimeAsync(s, "not-a-real-code");
        Assert.Equal("ticket_not_found", await unknown.CodeAsync(HttpStatusCode.Conflict));

        var wrongEvent = await ScanAtGateTimeAsync(s, other.Codes[0]);
        Assert.Equal("ticket_wrong_event", await wrongEvent.CodeAsync(HttpStatusCode.Conflict));

        // The customer cancels one order: its tickets are no longer valid.
        var cancelled = await _client.CallAsync(HttpMethod.Post, $"/api/orders/{s.OrderId}/cancellation", s.Customer);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var refused = await ScanAtGateTimeAsync(s, s.Codes[0]);
        Assert.Equal("ticket_invalid", await refused.CodeAsync(HttpStatusCode.Conflict));

        Assert.Equal(["ticket_cancelled", "ticket_not_found", "ticket_wrong_event"], (await ScansAsync(s.EventId)).Select(x => x.Reason!).Order());
    }

    [Fact]
    public async Task A_cancelled_event_admits_nobody()
    {
        var s = await SetupAsync();
        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.CallAsync(HttpMethod.Post, $"/api/events/{s.EventId}/cancel", s.Organizer)).StatusCode);

        var refused = await ScanAtGateTimeAsync(s, s.Codes[0]);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.ProblemAsync();
        Assert.Equal("ticket_invalid", problem.GetProperty("code").GetString());
        Assert.Equal("event_cancelled", problem.GetProperty("details").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Scanning_is_open_from_two_hours_before_the_start_until_the_end()
    {
        var s = await SetupAsync(seats: 1);
        var start = InDays(10);

        HttpResponseMessage? early = null, late = null, open = null;
        await factory.Clock.AtAsync(start.AddHours(-3), async () => early = await ScanAsync(s, s.Codes[0]));
        await factory.Clock.AtAsync(start.AddDays(2), async () => late = await ScanAsync(s, s.Codes[0]));
        await factory.Clock.AtAsync(start.AddMinutes(-119), async () => open = await ScanAsync(s, s.Codes[0]));

        Assert.Equal("outside_check_in_window", await early!.CodeAsync(HttpStatusCode.Conflict));
        Assert.Equal("outside_check_in_window", await late!.CodeAsync(HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.OK, open!.StatusCode);
    }

    [Fact]
    public async Task Only_gate_staff_assigned_to_the_event_can_scan()
    {
        var s = await SetupAsync();
        var (unassigned, _) = await _client.UserWithRoleAsync(Roles.GateStaff);

        var notAssigned = await ScanAtGateTimeAsync(s, s.Codes[0], token: unassigned);
        Assert.Equal(HttpStatusCode.Forbidden, notAssigned.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScanAtGateTimeAsync(s, s.Codes[0], token: s.Customer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScanAtGateTimeAsync(s, s.Codes[0], token: s.Organizer)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.CallAsync(HttpMethod.Post, $"/api/events/{s.EventId}/check-ins", null, new { code = s.Codes[0], gate = "A" })).StatusCode);

        var noGate = await ScanAtGateTimeAsync(s, s.Codes[0], gate: "");
        Assert.Equal("validation_failed", await noGate.CodeAsync(HttpStatusCode.BadRequest));
        Assert.Empty(await ScansAsync(s.EventId));
    }

    [Fact]
    public async Task A_gate_staff_member_lists_only_the_events_they_are_assigned_to()
    {
        var s = await SetupAsync();
        await SetupAsync(); // another event, other staff

        var mine = await (await _client.CallAsync(HttpMethod.Get, "/api/my/gate-events", s.Staff)).JsonAsync();
        Assert.Equal(s.EventId, Assert.Single(mine.GetProperty("events").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.CallAsync(HttpMethod.Get, "/api/my/gate-events", s.Customer)).StatusCode);
    }

    [Fact]
    public async Task The_organizer_sees_attendance_of_their_own_event_only()
    {
        var s = await SetupAsync(seats: 3);
        await ScanAtGateTimeAsync(s, s.Codes[0], "North");
        await ScanAtGateTimeAsync(s, s.Codes[1], "South");
        await ScanAtGateTimeAsync(s, s.Codes[1], "South");

        var attendance = await (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{s.EventId}/attendance", s.Organizer)).JsonAsync();
        Assert.Equal(3, attendance.GetProperty("validTickets").GetInt32());
        Assert.Equal(2, attendance.GetProperty("admitted").GetInt32());
        Assert.Equal(1, attendance.GetProperty("rejectedScans").GetInt32());
        Assert.Equal(["North", "South"], attendance.GetProperty("gates").EnumerateArray().Select(g => g.GetProperty("gate").GetString()));

        var other = (await _client.UserWithRoleAsync(Roles.Organizer)).Token;
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.CallAsync(HttpMethod.Get, $"/api/my/events/{s.EventId}/attendance", other)).StatusCode);
    }
}
