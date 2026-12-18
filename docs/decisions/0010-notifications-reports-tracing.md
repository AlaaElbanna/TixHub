# 0010 - Notifications, reports, PDF and tracing (milestone 3)

- Status: Accepted
- Date: 2026-12-17

## Decisions

### 1. Notifications module and the messaging provider
`Notifications` listens to messages and writes a row per email; a job sends them, so the provider can
fail without touching a purchase. Each row has a unique `Dedup` key (for example
`OrderConfirmed:{orderId}`), so a message that arrives twice makes one email.

Sending without duplicates: a row goes Pending, then Sending, then Sent. A clear failure
(provider says "not sent") goes back to Pending with a growing delay. When the answer is lost the row stays
Sending; after 60 seconds the job asks the provider's list of sent messages for the row's id before it
sends again. The id travels in a hidden `reference` field, which the customer never sees.
Rejected: accepting rare duplicates; making the simulator deduplicate (a real provider may not).
Known gap: a provider whose list lags behind could still produce a rare duplicate.

The messaging simulator (`src/Simulators/TixHub.MessagingSimulator`, port 5291) follows the SRS:
100 ms to 3 s, 10% failures, a list of sent messages. It adds the `reference` field and a
`/messages` query. `LostResponseRate` (default 0) makes it send and then fail, to exercise the check.
The email carries a link to the order, not the PDF.

### 2. Reminders and time changes
A job each minute asks Catalog for events starting in the next 24 hours and writes one reminder per
`(order, start time)`. Catalog has its own outbox, and changing the start of an event writes
`EventTimeChanged` in the same transaction. Customers with confirmed orders get a "new time" email;
if the new start is within 24 hours, that email replaces the reminder (the reminder row is marked Skipped).
This path is reached by editing an event after sales open (decision 0014).
A customer who confirms an order less than 24 hours before the start also gets a reminder.

### 3. Sales dashboard
`Reporting` keeps totals per category and per day, updated from `OrderConfirmed`. A table of processed
message ids, written in the same transaction, stops a repeated message from counting twice; increments
happen in the database. The dashboard reads only these tables, so it cannot slow sales. The day is
counted in `Reporting:TimeZone` (default Africa/Cairo). Organizers see only their own events (404 otherwise).
Cancellations and refunds will send reverse messages in M4. Orders confirmed before Reporting existed are not counted.

### 4. PDF
`GET /api/orders/{id}/tickets.pdf`: one file per order, a page per ticket, made on request with PDFsharp (MIT).
The time and place are read from Catalog at that moment. The QR is drawn as squares, because
PDFsharp's core package cannot read image files.

### 5. Tracing
The W3C trace id (`Activity`) that ASP.NET Core and `HttpClient` already carry is the single identifier. It is saved on
checkouts, outbox rows and notifications, and jobs and message handlers continue it, so one id follows an action from the request to
the email. Logs print it (`IncludeScopes`); the simulators receive `traceparent`.

### 6. Messages and failures
Each message handler runs on its own, so a failing consumer cannot stop another one (NFR-6). A message that fails is
tried again. An outbox message that cannot be sent does not hold up the ones behind it.

### 7. One command
`./start.ps1` starts both simulators, the API and the web app, and stops them on Ctrl+C. `-RabbitMq` switches the transport.
