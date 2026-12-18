# Load tests (NFR-1, NFR-2, NFR-7)

Run on 2026-12-17, on one Windows 11 laptop (12 logical processors), with SQL Server, the API, both
simulators and the load tool **all on the same machine**. The load tool shares the CPU with the API, so
these numbers are not better than a separate load machine would give.

## How to repeat

Start the API and the simulators in Release mode with quiet logging (verbose development logging slows every request):

```powershell
$env:Logging__LogLevel__Default = 'Warning'; $env:Logging__LogLevel__Microsoft = 'Warning'
dotnet run -c Release --project src/Simulators/TixHub.PaymentSimulator --launch-profile http
dotnet run -c Release --project src/Simulators/TixHub.MessagingSimulator --launch-profile http
dotnet run -c Release --project src/TixHub.Api --launch-profile http
```

Then, with `TIXHUB_ADMIN_EMAIL` and `TIXHUB_ADMIN_PASSWORD` set (the dev admin, used only to make an organizer for the test data):

```powershell
dotnet run -c Release --project tests/TixHub.LoadTests -- browse --rate 5000 --seconds 30
dotnet run -c Release --project tests/TixHub.LoadTests -- one-seat
dotnet run -c Release --project tests/TixHub.LoadTests -- checkout --customers 200 --concurrency 50
```

Each run creates its own organizer, venue, event and customers.

## Results

| Requirement | Test | Result | Verdict |
|---|---|---|---|
| NFR-1 | 5,000 requests per second for 30 s, half event details and half seat map | 4,996 successful per second, every answer 200. Details p95 15.9 ms, seat map p95 16.3 ms (p99 about 55 ms, max 176 ms) | Met (target p95 under 200 ms) |
| NFR-2 | 100 customers reserve the same seat at the same moment | 1 created, 99 conflicts (`seats_unavailable`), no other answer; exactly one order holds the seat | Met |
| NFR-7 | 200 customers reserve and pay, 50 at a time, simulator at its normal settings | Reserve p95 410 ms. Pay p95 5,513 ms (p50 2.6 s, p99 5.8 s, max 6.1 s) | Met, with a thin margin on payment |
| NFR-10 | 60 customers buy 180 tickets for an event that starts in an hour; 20 scans at a time, every ticket twice | First scan (admits): p50 19.7 ms, p95 76.3 ms, max 79 ms. Second scan (refused): p95 30.5 ms. 180 of 180 admitted once, 0 admitted on the second pass | Met (target p95 under 100 ms) |

The same two concurrency checks also run in the automated tests (`ConcurrencyTests`): 100 customers on one seat, and 60 customers asking for overlapping groups of three seats (no seat is ever given twice).

## Notes

- **Payment answers in NFR-7:** 147 completed, 43 refused (409 `payment_failed`, the simulator's 20% failure rate) and 10 answered 202 after the 5.5 s wait (the simulator's 5% silence). The 202 answers
  decide the p95: they take about 5.5 s, so the p95 sits just under the 6 s limit and the slowest request went over it. If the silent answers were more than 5% of requests, or the machine were busier, the p95
  could pass 6 s. Waiting less than 5.5 s before answering 202 would give more room; it is a trade against customers who would get an answer if they waited a little longer.
- **NFR-1 is measured at a steady request rate** (the tool sends requests on schedule whether or not earlier ones came back), which is stricter than a fixed number of waiting clients.
- **NFR-10** is measured with `scan` (`dotnet run -c Release --project tests/TixHub.LoadTests -- scan`) on one laptop, at 20 scans at a time (about 700 per second), which is far more than one gate does; the p95 is lower with fewer at a time. A closer look at one gate with a cold start was not done.
- Not measured: a load run on separate machines, longer runs than 30 s, or the cached paths with a cold cache.
