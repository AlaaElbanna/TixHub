# 0012 - Event cancellation by the organizer (milestone 4, F9)

- Status: Accepted
- Date: 2026-12-17

## Decisions

1. **Fast answer, work afterwards.** Cancelling changes the event in Catalog and writes an `EventCancelled` message in the same
   transaction, so the request does no more than that (it does not depend on the number of tickets). Ticketing records the cancellation
   (`EventCancellations`, one row per event, a repeated message changes nothing).
2. **Batches that can stop anywhere.** A job takes 500 confirmed orders at a time and, in one transaction, cancels them, invalidates
   their tickets, frees their seats and writes a full refund (BR-6) and an `OrderCancelled` message for each. What is left is whatever is
   still confirmed, so after a restart the next run simply continues. Exactly once: the unique refund per order and the order's state.
   Unpaid reservations of the event expire.
3. **From the moment of cancellation nothing can be bought.** Catalog stops selling the event at once; paying an existing reservation
   answers `event_cancelled`; a payment that succeeds after the cancellation is refunded in full instead of confirmed.
4. **Refunds in parallel.** The job sends refunds `Refunds:Parallelism` at a time (default 32), in rounds, for up to 50 seconds per minute.
   The gateway takes 0.2 to 5 seconds per call, so about 20,000 refunds take roughly half an hour at 32; the real limit is the
   gateway's speed. The SRS sets no time for refunds to finish, only that they continue after the response.
5. **One email per buyer and event.** The notification key is `(event, customer)`, so a buyer with two orders gets one email, with no
   amount (it may cover several orders). Buyers whose payment was still in flight when the event was cancelled get no email.
6. **Progress and retry.** `GET /api/my/events/{id}/cancellation` shows the total, refunded, pending and failed (with the failed list);
   `POST .../retry` makes the failed ones pending again with a fresh count of attempts. A refund fails after 5 clear refusals.
   Only the event's organizer can see or retry them.

## Not measured
The 2-second answer for 20,000 tickets and the half-hour estimate have not been measured; there is no load test yet.
