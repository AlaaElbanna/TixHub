# 0009 - Ticketing and Payments (milestone 2)

- Status: Accepted
- Date: 2026-12-17

## Context

Milestone 2 covers seat reservation (F5), checkout and payment (F6), and orders and tickets
(F7, without the PDF). The key rules are that a seat belongs to one reservation or order at a
time under any load (BR-1, NFR-2), a customer holds at most 6 seats per event (BR-3), a
reservation lasts 10 minutes (BR-2), and nobody is charged twice for the same order.

## Decisions

### 1. Two modules

`Ticketing` owns reservations, orders and tickets. `Payments` owns every money movement and
talks to the gateway. They know each other only through `Payments.Contracts`.
`Ticketing` reads prices and seats through `Catalog.Contracts`; `Catalog` reads which seats
are taken through an interface that `Ticketing` implements.

| Option | For | Against |
|---|---|---|
| One module | Least code | Gateway handling mixed into booking rules |
| **Two modules** | Clear responsibilities; cancellation by refund (M4) reuses `Payments` | Messages and contracts between them |
| A separate payments service | Isolated from the API | A second program to run and watch |

### 2. The database decides who gets a seat

A table of seat claims has the primary key `(EventId, SeatId)`. A reservation writes one row
per seat in one transaction; a duplicate key rolls everything back, so a reservation takes all
its seats or none, and `seats_unavailable` names the seats that are taken. There is no
"check, then write" step, so it holds with any number of instances.

Rejected: checking then writing (races), row locks (queues and deadlocks), a lock in Redis
(another service, and the guarantee is lost if it fails).

An ended reservation frees its seats at once: a new reservation first deletes expired claims
for its seats. A job then marks the order Expired.

### 3. Six seats per customer

Every claim also has a slot from 1 to 6, unique for `(EventId, CustomerId, Slot)`, and a
check constraint keeps the slot in range. Two requests from the same customer at once cannot
pass six, because they would need the same slots. A request that loses a race looks again.

### 4. The reservation is the order

A reservation is an `Order` in `PendingPayment` with an `ExpiresAt`. Its states are
PendingPayment, Confirmed, Expired, Cancelled and Refunded. The price of each seat is fixed
in the order when it is created (BR-9).

### 5. Paying

`Payments` writes a payment with a request id **before** it calls the gateway, and calls it
outside any database transaction.

| Gateway answer | Result |
|---|---|
| Succeeded | Succeeded |
| Declined or technical error | Failed; the customer tries again with a **new** request id |
| No answer in 5.5 seconds | Pending; asked again with the **same** request id |

A Pending payment is never retried under a new id, because the money may have moved. The
customer waits at most 5.5 seconds (NFR-7); then the API answers `202` and the page keeps
asking while the job continues the payment.

### 6. Orchestrator

`CheckoutOrchestrator` in `Ticketing` moves a saved `Checkout` through Charging, Paid and
Completed, or through Refunding to Refunded. Each step is saved, and each can be repeated, so
a job that runs every minute continues anything left after a crash. Confirming the order,
making the seats permanent, issuing the tickets and writing the outbox message happen in one
transaction. A unique index allows one payment at a time for an order.

If the payment succeeds after the reservation ended, the seats still free are taken again and
the order is confirmed; if another customer has them, the customer is refunded in full and
told why (F6).

Rejected: one handler doing everything (a crash after the charge loses the tickets), events
between modules (the flow is spread out), a saga library (a paid licence in newer versions).

### 7. Messages

A confirmed order writes a row in an outbox, in the same transaction. A job sends the rows to
a transport. `Messaging:Transport` is `InProcess` (the default) or `RabbitMq`; the second
publishes with confirmations to a durable exchange and queue, and consumers acknowledge only
after handling. A message can arrive twice, so handlers must be repeatable.

`docker-compose.yml` starts RabbitMQ. The RabbitMQ transport was run against a real broker (RabbitMQ 4.4.2 in Docker) on 2026-12-18:

- The API created the durable fanout exchange `tixhub`, the durable queue `tixhub.api` and the binding, with one consumer.
- A paid order was published once, delivered once and acknowledged once; its confirmation email was Sent.
- With the broker stopped, a paid order still confirmed and its message stayed in the outbox. After the broker started again the
  message was delivered within 20 seconds, the consumer reconnected by itself, the outbox was empty and one email was sent.

Not tried: the broker losing its data, many messages at once, or two API instances on the same queue.

### 8. Tickets

A ticket code is 128 random bits (base64url), unique, and cannot be guessed. The QR image is
made on request from the code and is sent only to the ticket's owner.

### 9. Payment gateway simulator

`src/Simulators/TixHub.PaymentSimulator`, as in the SRS: 200 ms to 5 s per call, 20% failures
(split between declines and technical errors), 5% of calls silent for 35 seconds, and
repeated request ids return the first result without a second charge. Every charge and
refund can be listed at `/records`. Its records are kept in memory.

### 10. Seat map

The layout stays cached for 5 minutes. The set of taken seats is cached for 4 seconds, so the
map is at most 5 seconds behind (NFR-3). Reserving always reads the database.
