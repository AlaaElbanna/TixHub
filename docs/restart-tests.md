# Restart tests (NFR-4)

Run on 2026-12-17 on one laptop. The API was **killed without warning** (`taskkill /F`, no graceful shutdown)
while work was in flight, then started again. SQL Server and both simulators kept running, so the simulators'
records show what really reached the gateway. Load is made by `tests/TixHub.LoadTests` (`burst` and `cancel-burst`);
`tests/TixHub.LoadTests/restart-helper.ps1` starts and kills the processes (`sims`, `api`, `killapi`, `killall`).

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

## What this shows and does not show

- No confirmed order, payment, refund or pending notification was lost, and nothing moved twice (NFR-4 and NFR-5 for these runs).
- It is one run of each scenario, not a repeated or randomized one. The kill landed while the work was in flight (in the second run, 33 payment records
  were left unanswered by the kill), but the exact moment of the kill was not varied.
- Only the API was restarted. A restart of SQL Server or the simulators was not tried. The simulators keep their records in memory, so
  restarting one of them would lose its record of what it had done.
- When the database of an earlier run is kept and a *fresh* payment simulator is used, orders that were waiting from the earlier run
  are tried again and the new simulator records them as new charges. The first run above showed this as 10 extra gateway records
  from an older event. It is a result of starting a new simulator on an old database, not of a restart.
