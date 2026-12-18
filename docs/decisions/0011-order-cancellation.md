# 0011 - Order cancellation by the customer (milestone 4, F8)

- Status: Accepted
- Date: 2026-12-17

## Decisions

1. **The refund is a record of its own.** The order becomes `Cancelled` at once; the money is tracked in a `Refunds` table
   (`Pending`, `Succeeded`, `Failed`). The order does not wait for the gateway, so tickets and seats are released immediately.
   Rejected: keeping the order `Confirmed` until the refund succeeds (tickets and seats stay held, against F8).
2. **Exactly once.** A unique index on the order id of `Refunds`, the order's state checked in the same transaction (and its row
   version), and a fixed refund request id (the gateway returns the first result for a repeated id).
3. **One transaction** cancels the order, invalidates its tickets (`InvalidatedAt`, BR-7), deletes its seat claims (the seats are
   on sale again and "Sold Out" is cleared), writes the refund and writes the `OrderCancelled` message.
4. **Amount and window.** 90% of the total rounded down to the cent (BR-5, BR-11). Allowed until 48 hours before the event's
   *current* start (read from Catalog when the request arrives). Later requests get `cancellation_window_closed` with the deadline in the title.
5. **Waiting for the gateway.** The request waits for the gateway for up to 5.5 seconds, like a payment. Then it answers with
   the refund's status (`Succeeded` or `Pending`) and the job continues it every minute. A clear refusal retries with a new
   request id; silence retries with the same id. After 5 refusals the refund becomes `Failed` and waits for a person (F9 lists them).
6. **Reports and email.** `OrderCancelled` takes the order's lines out of the sales totals (the original day, so `ConfirmedAt` is now
   stored) and sends the customer one email with the refund amount.
7. A confirmation email is not sent for an order that is already cancelled when its message is handled.
