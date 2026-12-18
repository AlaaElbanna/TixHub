# 0008 - Catalog module

- Status: Accepted
- Date: 2026-12-16

## Context

The Catalog covers venues (F2), events (F3), event discovery (F4) and assigning gate
staff (US-1.3). Seat reservation and payment belong to a later module.

## Decisions

### 1. One module

Venues and events live in one `Catalog` module, with its own `catalog` schema. Events
depend on a venue's seats, so splitting them would add calls between modules for little
gain.

### 2. Venues, layouts and categories

| Topic | Decision | Rejected, and why |
|---|---|---|
| Editing a layout | The whole layout is sent in one request (rows with seat counts) | One endpoint per small change: many endpoints, and a large edit could stop half way |
| Two people editing | The layout has a version; a save made on an old version is refused with `layout_changed` | Last save wins: silently loses work |
| Unchanged seats | The server keeps seats that match by section, row and number | Recreating all seats would break the categories of unpublished events |
| Ticket categories | Cover whole rows; seats are still stored one by one | Picking single seats: not needed now |
| Early-bird | A price per category and one end date per event (the SRS leaves this open) | An end date per category |
| City | Taken from the venue | A city field on the event could contradict the venue |
| Price | Greater than zero; the early-bird price is lower than the category price | Free tickets: not in the SRS |

### 3. Event states

Draft, Published, On Sale, Sold Out, Completed and Cancelled, as in F3. Only methods on
the `Event` entity change the state. A change that is not allowed returns
`event_state_invalid` (409) with the current state.

- Details, prices and categories can change in Draft and Published only. Details and times
  can also change after sales open (decision 0014); prices, categories and seats cannot.
- There is no way back from Published to Draft.
- The opening time of sales is set at publishing, is before the event starts, and can
  change until sales open.
- Sold Out is set by the ticketing module later; nothing reaches it in the first milestone.

### 4. Time-based changes

| Option | For | Against |
|---|---|---|
| A hosted worker checking every few seconds or every minute | No library | Retries and monitoring are ours |
| Compute the state from the clock | Exact, no job | No moment at which sales "open", so nothing can react to it |
| Our own scheduler that sleeps until the next time | Exact, no idle checks | The most code; several instances need extra work |
| Quartz.NET | Exact and persistent | Many tables, no dashboard |
| Delayed messages in RabbitMQ | No polling | Not built for scheduling; a changed time leaves an old message |
| **Hangfire** | Persistent, retries, dashboard, several instances | Polls the database; the state can lag by up to 15 seconds |

**Chosen: Hangfire**, with one recurring job every minute, the default polling interval
and SQL Server storage. The job opens sales for published events whose time has come and
completes events that have ended.

Booking never depends on the job: whether a seat can be reserved is checked against the
current time (opening time reached, event not started). Opening times are whole minutes.
The Hangfire dashboard accepts local requests only, because a browser page cannot send the
access token that is kept in memory.

### 5. Gate staff

The organizer assigns gate staff by email. Catalog asks Identity through an interface in
`Identity.Contracts`. An unknown email and a user without the Gate Staff role both return
`gate_staff_not_found`, so the endpoint does not reveal who has an account. Catalog never
reads Identity's tables, and keeps only the event and user ids.

### 6. Ownership

Venues and events store the organizer's id, taken from the access token. Queries filter by
it, so another organizer's venue or event returns 404 and a Draft is not revealed. A wrong
role returns 403. The administrator cannot edit organizers' events. Each organizer
endpoint has a test that another organizer is refused.

### 7. Money

`decimal`, stored as `decimal(18,2)`, in one configured currency: EGP. A price with more
than two decimals is refused, not rounded. Refund percentages are rounded down to the
piastre (BR-11).

### 8. Caching

The load target (NFR-1) names two endpoints, event details and the seat map, so only their
slow-changing data is cached, with .NET `HybridCache` in memory. It also lets only one
request load a missing entry.

| Data | Cached | Why |
|---|---|---|
| Event details and categories | Yes, 5 minutes | Heavy load, rarely changes |
| Seat map layout: rows, seats and each seat's category | Yes, 5 minutes | The heaviest query; fixed once sales open |
| Event list | No | Not in NFR-1, and each filter and page would be its own entry; indexes are enough |
| Seat status | Later, with seat reservation, at most 5 seconds (NFR-3) | Until then every seat is available |
| Current price | No | Depends on the time (early-bird) |

A cached entry is removed when the event is changed, cancelled or changes state, or when
the venue layout changes. Reserving a seat always reads the database. All queries are
no-tracking projections, with indexes on city, category and start time, and pages of at
most 50. With more than one instance, a shared cache would be needed. The load target
still needs a load test.

### 9. Layout changes and published events

A published event must keep every seat in exactly one category. Seats added to an existing
row join that row's category, but a new row has none.

| Option | For | Against |
|---|---|---|
| **Refuse the save** | The organizer sees the problem at once | No new rows while an event at the venue is Published |
| Accept it and do not open sales until the categories are fixed | More freedom to edit | Sales could fail to open at the chosen time |

**Chosen: refuse the save.** A layout change that would leave a Published event with seats
in no category returns `layout_breaks_published_event` (409), naming the events.
