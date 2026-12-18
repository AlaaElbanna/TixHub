// Load tests for NFR-1 (browsing), NFR-2 (one seat, 100 customers), NFR-7 (reserve and pay) and NFR-10 (gate scans).
//
//   dotnet run -c Release --project tests/TixHub.LoadTests -- <scenario> [options]
//
// Scenarios:
//   browse    Event details and seat map at a fixed request rate. Options: --rate 5000 --seconds 30
//   one-seat  100 customers reserve the same seat at the same moment, then the seat count is checked.
//   checkout  Customers reserve and pay for seats. Options: --customers 200 --concurrency 50
//   scan      Customers buy tickets for an event that starts in an hour, then gate staff scan every ticket, then again. Options: --customers 60 --concurrency 20
//
// Common options: --url http://localhost:5184. The admin account is read from TIXHUB_ADMIN_EMAIL and
// TIXHUB_ADMIN_PASSWORD (used only to make an organizer for the test data).
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

var options = args.Skip(1).Chunk(2).Where(c => c.Length == 2).ToDictionary(c => c[0].TrimStart('-'), c => c[1]);
string Option(string name, string fallback) => options.GetValueOrDefault(name, fallback);

var baseUrl = Option("url", "http://localhost:5184");
var scenario = args.FirstOrDefault() ?? "";
var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 2000, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
{
    BaseAddress = new Uri(baseUrl),
    Timeout = TimeSpan.FromSeconds(60),
};

return scenario switch
{
    "browse" => await Browse(int.Parse(Option("rate", "5000")), int.Parse(Option("seconds", "30"))),
    "one-seat" => await OneSeat(),
    "checkout" => await Checkout(int.Parse(Option("customers", "200")), int.Parse(Option("concurrency", "50"))),
    "burst" => await Burst(int.Parse(Option("customers", "150"))),
    "scan" => await Scan(int.Parse(Option("customers", "60")), int.Parse(Option("concurrency", "20"))),
    "cancel-burst" => await CancelBurst(int.Parse(Option("customers", "100")), int.Parse(Option("cancel-after", "0"))),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("Scenarios: browse | one-seat | checkout. See the comment at the top of Program.cs.");
    return 2;
}

async Task<string> Token(string email, string password)
{
    var response = await http.PostAsJsonAsync("/api/auth/login", new { email, password });
    response.EnsureSuccessStatusCode();
    return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
}

async Task<(string Id, string Token)> Customer(string password, string tag, int i)
{
    var email = $"load{tag}{i}@tixhub.local";
    var created = await http.PostAsJsonAsync("/api/auth/register", new { email, password, fullName = "Load Test" });
    created.EnsureSuccessStatusCode();
    return ((await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetString()!, await Token(email, password));
}

async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? token, object? body = null)
{
    using var request = new HttpRequestMessage(method, url);
    if (token is not null)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    if (body is not null)
    {
        request.Content = JsonContent.Create(body);
    }

    return await http.SendAsync(request);
}

/// <summary>An event on sale with one section A and the given rows, plus its seat ids.</summary>
async Task<(string EventId, List<string> Seats, string Organizer)> SaleEvent(string tag, params (string Row, int Seats)[] rows) =>
    await SaleEventStarting(tag, TimeSpan.FromDays(10), rows);

async Task<(string EventId, List<string> Seats, string Organizer)> SaleEventStarting(string tag, TimeSpan startsIn, (string Row, int Seats)[] rows)
{
    var password = "Load-Test-2026!x";
    var adminEmail = Environment.GetEnvironmentVariable("TIXHUB_ADMIN_EMAIL") ?? throw new InvalidOperationException("Set TIXHUB_ADMIN_EMAIL.");
    var adminPassword = Environment.GetEnvironmentVariable("TIXHUB_ADMIN_PASSWORD") ?? throw new InvalidOperationException("Set TIXHUB_ADMIN_PASSWORD.");
    var admin = await Token(adminEmail, adminPassword);
    var (organizerId, _) = await Customer(password, $"org{tag}", 0);
    (await Send(HttpMethod.Post, $"/api/admin/users/{organizerId}/roles", admin, new { role = "Organizer" })).EnsureSuccessStatusCode();
    var organizer = await Token($"load{"org" + tag}0@tixhub.local", password);

    var venue = await (await Send(HttpMethod.Post, "/api/venues", organizer,
        new { name = "Load Hall", address = "1 St", city = "Cairo", capacity = rows.Sum(r => r.Seats) })).Content.ReadFromJsonAsync<JsonElement>();
    var venueId = venue.GetProperty("venueId").GetString();
    (await Send(HttpMethod.Put, $"/api/venues/{venueId}/layout", organizer,
        new { version = 0, sections = new[] { new { name = "A", rows = rows.Select(r => new { name = r.Row, seats = r.Seats }) } } })).EnsureSuccessStatusCode();

    var start = DateTimeOffset.UtcNow;
    var created = await (await Send(HttpMethod.Post, "/api/events", organizer, new
    {
        venueId, title = $"Load {tag}", description = "load", category = "Music",
        startsAt = start.Add(startsIn).ToString("o"), endsAt = start.Add(startsIn).AddDays(1).ToString("o"),
    })).Content.ReadFromJsonAsync<JsonElement>();
    var eventId = created.GetProperty("eventId").GetString()!;
    (await Send(HttpMethod.Put, $"/api/events/{eventId}/ticket-categories", organizer, new
    {
        earlyBirdEndsAt = start.AddDays(2).ToString("o"),
        categories = new[] { new { name = "Regular", price = 100, earlyBirdPrice = 80, rows = rows.Select(r => new { section = "A", row = r.Row }) } },
    })).EnsureSuccessStatusCode();
    var opens = new DateTimeOffset(start.Year, start.Month, start.Day, start.Hour, start.Minute, 0, TimeSpan.Zero).AddDays(-1);
    (await Send(HttpMethod.Post, $"/api/events/{eventId}/publish", organizer, new { salesOpenAt = opens.ToString("o") })).EnsureSuccessStatusCode();

    // The scheduler opens sales within a minute.
    for (var i = 0; i < 90; i++)
    {
        var details = await (await Send(HttpMethod.Get, $"/api/events/{eventId}", null)).Content.ReadFromJsonAsync<JsonElement>();
        if (details.TryGetProperty("state", out var state) && state.GetString() == "OnSale")
        {
            break;
        }

        await Task.Delay(1000);
    }

    var map = await (await Send(HttpMethod.Get, $"/api/events/{eventId}/seat-map", null)).Content.ReadFromJsonAsync<JsonElement>();
    var seats = map.GetProperty("sections")[0].GetProperty("rows").EnumerateArray()
        .SelectMany(r => r.GetProperty("seats").EnumerateArray()).Select(s => s.GetProperty("id").GetString()!).ToList();
    return (eventId, seats, organizer);
}

static double Percentile(List<double> sortedMs, double p) =>
    sortedMs.Count == 0 ? 0 : sortedMs[Math.Min(sortedMs.Count - 1, (int)Math.Ceiling(p * sortedMs.Count) - 1)];

static void Report(string name, List<double> ms, Dictionary<string, int> outcomes, double seconds)
{
    ms.Sort();
    Console.WriteLine($"{name}: {ms.Count} requests, {ms.Count / seconds:F0} per second, p50 {Percentile(ms, 0.5):F1} ms, p95 {Percentile(ms, 0.95):F1} ms, p99 {Percentile(ms, 0.99):F1} ms, max {(ms.Count == 0 ? 0 : ms[^1]):F1} ms");
    Console.WriteLine($"  answers: {string.Join(", ", outcomes.OrderBy(o => o.Key).Select(o => $"{o.Key} x {o.Value}"))}");
}

async Task<int> Browse(int rate, int seconds)
{
    var tag = Guid.NewGuid().ToString("N")[..6];
    var (eventId, _, _) = await SaleEvent(tag, ("1", 50), ("2", 50), ("3", 50), ("4", 50));
    var urls = new[] { $"/api/events/{eventId}", $"/api/events/{eventId}/seat-map" };

    // Warm up so the first requests do not measure start-up.
    for (var i = 0; i < 200; i++)
    {
        await Send(HttpMethod.Get, urls[i % 2], null);
    }

    var latencies = new List<double>[2] { new(), new() };
    var outcomes = new Dictionary<string, int>();
    var lockObject = new object();
    var started = Stopwatch.StartNew();
    var tasks = new List<Task>();
    long sent = 0;
    Console.WriteLine($"Browsing at {rate} requests per second for {seconds} s (details and seat map, half each) ...");
    while (started.Elapsed.TotalSeconds < seconds)
    {
        // At every moment send as many requests as the rate says should have been sent by now.
        var due = (long)(started.Elapsed.TotalSeconds * rate);
        while (sent < due)
        {
            var which = (int)(sent % 2);
            sent++;
            tasks.Add(Task.Run(async () =>
            {
                var watch = Stopwatch.StartNew();
                string outcome;
                try
                {
                    using var response = await http.GetAsync(urls[which], HttpCompletionOption.ResponseContentRead);
                    outcome = ((int)response.StatusCode).ToString();
                }
                catch (Exception e)
                {
                    outcome = e.GetType().Name;
                }

                var ms = watch.Elapsed.TotalMilliseconds;
                lock (lockObject)
                {
                    latencies[which].Add(ms);
                    outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
                }
            }));
        }

        await Task.Delay(2);
    }

    await Task.WhenAll(tasks);
    var elapsed = started.Elapsed.TotalSeconds;
    Report("event details", latencies[0], outcomes, elapsed);
    Report("seat map     ", latencies[1], new Dictionary<string, int>(), elapsed);
    Console.WriteLine($"answers (both): {string.Join(", ", outcomes.OrderBy(o => o.Key).Select(o => $"{o.Key} x {o.Value}"))}");
    var all = latencies.SelectMany(l => l).Order().ToList();
    var ok = outcomes.GetValueOrDefault("200");
    var p95 = Percentile(all, 0.95);
    Console.WriteLine($"NFR-1: {ok / elapsed:F0} successful per second (target 5000), p95 {p95:F1} ms (target under 200) -> {(ok / elapsed >= rate * 0.98 && p95 < 200 && ok == all.Count ? "MET" : "NOT MET")}");
    return 0;
}

async Task<int> OneSeat()
{
    var tag = Guid.NewGuid().ToString("N")[..6];
    var password = "Load-Test-2026!x";
    var (eventId, seats, _) = await SaleEvent(tag, ("1", 5));
    var seat = seats[0];
    var customers = await Task.WhenAll(Enumerable.Range(1, 100).Select(i => Customer(password, tag, i)));

    var gate = new TaskCompletionSource();
    var calls = customers.Select(async c =>
    {
        await gate.Task;
        var watch = Stopwatch.StartNew();
        using var response = await Send(HttpMethod.Post, $"/api/events/{eventId}/reservations", c.Token, new { seatIds = new[] { seat } });
        return (Status: (int)response.StatusCode, Ms: watch.Elapsed.TotalMilliseconds);
    }).ToList();
    gate.SetResult();
    var results = await Task.WhenAll(calls);

    var outcomes = results.GroupBy(r => r.Status.ToString()).ToDictionary(g => g.Key, g => g.Count());
    Report("reservations", results.Select(r => r.Ms).ToList(), outcomes, Math.Max(0.001, results.Max(r => r.Ms) / 1000));

    // Seat count check: one order holds the seat.
    var holders = 0;
    foreach (var c in customers)
    {
        var orders = await (await Send(HttpMethod.Get, "/api/orders", c.Token)).Content.ReadFromJsonAsync<JsonElement>();
        var list = orders.ValueKind == JsonValueKind.Object ? orders.GetProperty("orders") : orders;
        holders += list.EnumerateArray().Count(o => o.GetProperty("status").GetString() == "PendingPayment");
    }

    var met = outcomes.GetValueOrDefault("201") == 1 && outcomes.GetValueOrDefault("409") == 99 && holders == 1;
    Console.WriteLine($"NFR-2: created {outcomes.GetValueOrDefault("201")}, conflicts {outcomes.GetValueOrDefault("409")}, orders holding the seat {holders} -> {(met ? "MET" : "NOT MET")}");
    return met ? 0 : 1;
}

async Task<int> Checkout(int customerCount, int concurrency)
{
    var tag = Guid.NewGuid().ToString("N")[..6];
    var password = "Load-Test-2026!x";
    var rows = Enumerable.Range(1, (customerCount + 19) / 20).Select(r => (r.ToString(), 20)).ToArray();
    var (eventId, seats, _) = await SaleEvent(tag, rows);
    Console.WriteLine($"Making {customerCount} customers ...");
    var customers = new List<(string Id, string Token)>();
    using (var limit = new SemaphoreSlim(20))
    {
        customers.AddRange(await Task.WhenAll(Enumerable.Range(1, customerCount).Select(async i =>
        {
            await limit.WaitAsync();
            try { return await Customer(password, tag, i); } finally { limit.Release(); }
        })));
    }

    var reserve = new List<double>();
    var pay = new List<double>();
    var reserveOutcomes = new Dictionary<string, int>();
    var payOutcomes = new Dictionary<string, int>();
    var lockObject = new object();
    var started = Stopwatch.StartNew();
    using var gate = new SemaphoreSlim(concurrency);
    Console.WriteLine($"Reserve and pay for {customerCount} seats, {concurrency} at a time ...");
    await Task.WhenAll(customers.Select(async (c, i) =>
    {
        await gate.WaitAsync();
        try
        {
            var watch = Stopwatch.StartNew();
            using var reserved = await Send(HttpMethod.Post, $"/api/events/{eventId}/reservations", c.Token, new { seatIds = new[] { seats[i] } });
            var reserveMs = watch.Elapsed.TotalMilliseconds;
            lock (lockObject)
            {
                reserve.Add(reserveMs);
                reserveOutcomes[((int)reserved.StatusCode).ToString()] = reserveOutcomes.GetValueOrDefault(((int)reserved.StatusCode).ToString()) + 1;
            }

            if (reserved.StatusCode != HttpStatusCode.Created)
            {
                return;
            }

            var orderId = (await reserved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetString();
            watch.Restart();
            using var paid = await Send(HttpMethod.Post, $"/api/orders/{orderId}/payment", c.Token);
            var payMs = watch.Elapsed.TotalMilliseconds;
            var label = ((int)paid.StatusCode).ToString();
            if (paid.StatusCode == HttpStatusCode.OK)
            {
                label += " " + (await paid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString();
            }

            lock (lockObject)
            {
                pay.Add(payMs);
                payOutcomes[label] = payOutcomes.GetValueOrDefault(label) + 1;
            }
        }
        finally
        {
            gate.Release();
        }
    }));
    var elapsed = started.Elapsed.TotalSeconds;
    Report("reserve", reserve, reserveOutcomes, elapsed);
    Report("pay    ", pay, payOutcomes, elapsed);
    var r95 = Percentile(reserve.Order().ToList(), 0.95);
    var p95 = Percentile(pay.Order().ToList(), 0.95);
    Console.WriteLine($"NFR-7: reserve p95 {r95:F0} ms, pay p95 {p95:F0} ms (target under 6000) -> {(r95 < 6000 && p95 < 6000 ? "MET" : "NOT MET")}");
    return 0;
}

// Restart tests (NFR-4). These only create the load; the script that kills and restarts the API lives
// in docs/restart-tests.md. Failures of requests are expected while the API is down.
async Task<List<(string Id, string Token)>> Customers(string password, string tag, int count)
{
    using var limit = new SemaphoreSlim(20);
    return (await Task.WhenAll(Enumerable.Range(1, count).Select(async i =>
    {
        await limit.WaitAsync();
        try { return await Customer(password, tag, i); } finally { limit.Release(); }
    }))).ToList();
}

async Task<int> Burst(int count)
{
    var tag = Guid.NewGuid().ToString("N")[..6];
    var rows = Enumerable.Range(1, (count + 19) / 20).Select(r => (r.ToString(), 20)).ToArray();
    var (eventId, seats, _) = await SaleEvent(tag, rows);
    var customers = await Customers("Load-Test-2026!x", tag, count);
    Console.WriteLine($"event: {eventId}");
    Console.WriteLine("ready");
    await Task.WhenAll(customers.Select(async (c, i) =>
    {
        try
        {
            using var reserved = await Send(HttpMethod.Post, $"/api/events/{eventId}/reservations", c.Token, new { seatIds = new[] { seats[i] } });
            var orderId = (await reserved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetString();
            using var paid = await Send(HttpMethod.Post, $"/api/orders/{orderId}/payment", c.Token);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            // The API was stopped on purpose.
        }
    }));
    Console.WriteLine("burst finished");
    return 0;
}

async Task<int> CancelBurst(int count, int cancelAfterSeconds)
{
    var tag = Guid.NewGuid().ToString("N")[..6];
    var rows = Enumerable.Range(1, (count + 19) / 20).Select(r => (r.ToString(), 20)).ToArray();
    var (eventId, seats, organizer) = await SaleEvent(tag, rows);
    var customers = await Customers("Load-Test-2026!x", tag, count);
    var confirmed = 0;
    await Task.WhenAll(customers.Select(async (c, i) =>
    {
        using var reserved = await Send(HttpMethod.Post, $"/api/events/{eventId}/reservations", c.Token, new { seatIds = new[] { seats[i] } });
        var orderId = (await reserved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetString();
        // Pay until the order is confirmed (declines get a new try).
        for (var attempt = 0; attempt < 8; attempt++)
        {
            using var paid = await Send(HttpMethod.Post, $"/api/orders/{orderId}/payment", c.Token);
            if (paid.IsSuccessStatusCode && paid.StatusCode == HttpStatusCode.OK)
            {
                Interlocked.Increment(ref confirmed);
                return;
            }
        }
    }));
    Console.WriteLine($"event: {eventId}");
    Console.WriteLine($"confirmed orders: {confirmed}");
    Console.WriteLine("ready");
    await Task.Delay(TimeSpan.FromSeconds(cancelAfterSeconds));
    using var cancelled = await Send(HttpMethod.Post, $"/api/events/{eventId}/cancel", organizer);
    Console.WriteLine($"cancel answered: {(int)cancelled.StatusCode}");
    return 0;
}

/// <summary>NFR-10: gate scans. Tickets are bought for an event that starts in an hour, so scanning is open.</summary>
async Task<int> Scan(int customerCount, int concurrency)
{
    var tag = Guid.NewGuid().ToString("N")[..6];
    const int seatsEach = 3;
    var rows = Enumerable.Range(1, (customerCount * seatsEach + 19) / 20).Select(r => (r.ToString(), 20)).ToArray();
    var (eventId, seats, organizer) = await SaleEventStarting(tag, TimeSpan.FromHours(1), rows);
    var customers = await Customers("Load-Test-2026!x", tag, customerCount);

    Console.WriteLine($"{customerCount} customers buy {seatsEach} seats each ...");
    await Task.WhenAll(customers.Select(async (c, i) =>
    {
        using var reserved = await Send(HttpMethod.Post, $"/api/events/{eventId}/reservations", c.Token,
            new { seatIds = seats.Skip(i * seatsEach).Take(seatsEach).ToArray() });
        var orderId = (await reserved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetString();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            using var paid = await Send(HttpMethod.Post, $"/api/orders/{orderId}/payment", c.Token);
            if (paid.StatusCode == HttpStatusCode.OK)
            {
                return;
            }
        }
    }));

    var codes = new List<string>();
    foreach (var c in customers)
    {
        var tickets = await (await Send(HttpMethod.Get, "/api/tickets", c.Token)).Content.ReadFromJsonAsync<JsonElement>();
        codes.AddRange(tickets.GetProperty("tickets").EnumerateArray().Select(t => t.GetProperty("code").GetString()!));
    }

    var password = "Load-Test-2026!x";
    var adminEmail = Environment.GetEnvironmentVariable("TIXHUB_ADMIN_EMAIL")!;
    var admin = await Token(adminEmail, Environment.GetEnvironmentVariable("TIXHUB_ADMIN_PASSWORD")!);
    var (staffId, _) = await Customer(password, $"staff{tag}", 0);
    (await Send(HttpMethod.Post, $"/api/admin/users/{staffId}/roles", admin, new { role = "GateStaff" })).EnsureSuccessStatusCode();
    (await Send(HttpMethod.Post, $"/api/events/{eventId}/gate-staff", organizer, new { email = $"loadstaff{tag}0@tixhub.local" })).EnsureSuccessStatusCode();
    var staff = await Token($"loadstaff{tag}0@tixhub.local", password);
    Console.WriteLine($"{codes.Count} tickets bought. Scanning {concurrency} at a time ...");

    // Warm up with codes that match nothing, so start-up is not measured.
    for (var i = 0; i < 50; i++)
    {
        await Send(HttpMethod.Post, $"/api/events/{eventId}/check-ins", staff, new { code = "warm-up", gate = "W" });
    }

    async Task<(List<double> Ms, Dictionary<string, int> Outcomes, double Seconds)> Pass(string name)
    {
        var ms = new List<double>();
        var outcomes = new Dictionary<string, int>();
        var lockObject = new object();
        var watch = Stopwatch.StartNew();
        using var limit = new SemaphoreSlim(concurrency);
        await Task.WhenAll(codes.Select(async (code, i) =>
        {
            await limit.WaitAsync();
            try
            {
                var one = Stopwatch.StartNew();
                using var response = await Send(HttpMethod.Post, $"/api/events/{eventId}/check-ins", staff, new { code, gate = $"Gate {i % 4}" });
                var elapsed = one.Elapsed.TotalMilliseconds;
                lock (lockObject)
                {
                    ms.Add(elapsed);
                    outcomes[((int)response.StatusCode).ToString()] = outcomes.GetValueOrDefault(((int)response.StatusCode).ToString()) + 1;
                }
            }
            finally { limit.Release(); }
        }));
        Report(name, ms, outcomes, watch.Elapsed.TotalSeconds);
        return (ms, outcomes, watch.Elapsed.TotalSeconds);
    }

    var first = await Pass("first scan (admit)  ");
    var second = await Pass("second scan (refused)");
    var worst = Math.Max(Percentile(first.Ms, 0.95), Percentile(second.Ms, 0.95));
    var admitted = first.Outcomes.GetValueOrDefault("200");
    Console.WriteLine($"NFR-10: p95 {worst:F1} ms (target under 100); admitted {admitted} of {codes.Count} tickets, second pass admitted {second.Outcomes.GetValueOrDefault("200")} -> {(worst < 100 && admitted == codes.Count && second.Outcomes.GetValueOrDefault("200") == 0 ? "MET" : "NOT MET")}");
    return 0;
}
