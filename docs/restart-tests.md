# Restart tests (NFR-4)

Run on 2026-12-17 on one laptop. The API was **killed without warning** (`taskkill /F`, no graceful shutdown)
while work was in flight, then started again. SQL Server and both simulators kept running, so the simulators'
records show what really reached the gateway. Load is made by `tests/TixHub.LoadTests` (`burst` and `cancel-burst`);
`tests/TixHub.LoadTests/restart-helper.ps1` starts and kills the processes (`sims`, `api`, `killapi`, `killall`, `startpay`, `startmsg`, `killpay`, `killmsg`).

## 1. Restart during checkout

150 customers reserved a seat each and paid at the same moment. Four seconds later the API was killed and restarted. After
about a minute (the jobs continue unfinished checkouts):

| Check | Result |
|---|---|
| Orders | 109 confirmed, 41 still waiting for payment (the simulator refused their payment, as it does for about 20%). Every checkout is `Completed` or `Failed`; none is stuck |
| Confirmed orders without a successful charge | 0 |
| Successful charges whose order is not confirmed | 0 |
| Orders with more than one charge | 0 |
| Charges recorded by the gateway for this event | 150, one per order, the same request ids as the database |
| Tickets | 109 for 109 confirmed orders |
| Confirmation emails | 109, one per confirmed order, all sent |

## 2. Restart during event cancellation

100 customers bought a seat each (all 100 orders confirmed), the organizer cancelled the event, and the API was killed about three
seconds later, while refunds were being sent. After the restart, 33 payment records were still waiting for an answer. The jobs finished
the work on their own: after four minutes every refund was `Succeeded`.

| Check | Result |
|---|---|
| Orders | 100 cancelled |
| Refunds | 100 succeeded, one per order, each for the full order total |
| Gateway refund records for these orders | 121: 100 succeeded and 21 refused (declined or technical error) that were tried again with a new request. **Each order has exactly one successful refund** |
| Tickets still valid on cancelled orders | 0 |
| Event cancellation | Done |
| Cancellation emails | 100, one per buyer, all sent |

## 3. Repeated and randomized runs (2026-12-18)

`tests/TixHub.LoadTests/restart-suite.ps1` repeats a scenario and checks the same invariants in SQL after each run: 60 customers
reserve and pay at once, something is broken while the work is in flight, it is repaired, the jobs are given up to five minutes to finish, then
the database is checked. Run it from the repository root after building the API, both simulators and the load tool in Release:

```
powershell -File tests\TixHub.LoadTests\restart-suite.ps1 -Scenario api-random -Runs 5
```

| Scenario | Runs | What was broken | Result |
|---|---|---|---|
| api-random | 5 | API killed 1 to 8 s after the burst started (1.1, 3.4, 6.1, 6.8, 8.0 s) | all checks held |
| payment-sim | 2 | payment simulator down 5 s | all checks held |
| messaging-sim | 2 | messaging simulator down 8 s | all checks held |
| db-outage | 2 | TixHub database set OFFLINE for 12 s, then ONLINE | all checks held |

"All checks held" means, in every one of the 11 runs: no confirmed order without a successful charge, no charge on an unconfirmed order, no order
charged twice, exactly one ticket per confirmed order, no ticket without a confirmed order, no stuck checkout, every confirmed order has one email sent,
and no duplicate emails. 42 to 55 of the 60 orders were confirmed in each run (the simulator refuses about 20% of payments by design).
Time until the jobs had settled: 60 to 190 s (the longest was the API kill at 1.1 s).

Limits of these runs:
- The database outage was made by taking the database offline (`ALTER DATABASE ... SET OFFLINE`), not by restarting the SQL Server service,
  because the service cannot be restarted without administrator rights on this machine. The API stayed running during it.
- The payment simulator keeps its records in memory, so after it was restarted its own records could not be compared with the database.
- The message broker was not part of these runs (in-process transport).

## What this shows and does not show

- No confirmed order, payment, refund or pending notification was lost, and nothing moved twice (NFR-4 and NFR-5 for these runs).
- Sections 1 and 2 are single runs. Section 3 repeats the checkout scenario with random kill moments and adds simulator and database outages. A real restart of the SQL Server service and a crash of the machine were not tried.
- When the database of an earlier run is kept and a *fresh* payment simulator is used, orders that were waiting from the earlier run
  are tried again and the new simulator records them as new charges. The first run above showed this as 10 extra gateway records
  from an older event. It is a result of starting a new simulator on an old database, not of a restart.
