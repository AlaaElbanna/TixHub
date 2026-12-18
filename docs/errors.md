# Error codes

Every error response has `status`, `code`, `title` and `traceId`. Some codes add
`details`, always with the shape listed here. See
[decision 0005](decisions/0005-errors.md).

A client should handle the codes it knows and show `title` for any other code.

## Codes used by every module

| Code | Status | `details` |
|---|---|---|
| `validation_failed` | 400 | Field name → list of messages, for example `{ "email": ["Email is not valid"] }` |
| `bad_request` | 400 and other 4xx | None. The request could not be read, for example a body that is not valid JSON |
| `unauthorized` | 401 | None |
| `forbidden` | 403 | None |
| `not_found` | 404 | None |
| `internal_error` | 500 | None |

Module codes are added here as each feature is built.

## Identity

| Code | Status | When | Details |
|---|---|---|---|
| `email_taken` | 409 | Register: an account with this email already exists | None |
| `invalid_credentials` | 401 | Login: wrong email or password. The response does not say which one | None |
| `account_locked` | 401 | Login: 5 wrong passwords in a row. Locked for 15 minutes | None |
| `refresh_token_invalid` | 401 | Refresh: the cookie is missing, unknown, expired or already used. A reused token also ends every session of that user | None |

## Catalog

| Code | Status | When | Details |
|---|---|---|---|
| `layout_changed` | 409 | Saving a layout made on an old version | None |
| `venue_has_open_sales` | 409 | Saving a layout while an event at the venue has sales open | None |
| `layout_breaks_published_event` | 409 | A saved layout would leave a published event with seats in no category | `{ "events": [{ "id", "title" }] }` |
| `event_state_invalid` | 409 | The action is not allowed in the event's state | `{ "state": "OnSale" }` |
| `seats_not_covered` | 409 | Publishing, or changing a published event's categories, leaves rows in no category | `{ "rows": [{ "section", "row" }] }` |
| `changed_meanwhile` | 409 | Someone else changed the event at the same moment | None |
| `gate_staff_not_found` | 404 | No user with this email has the Gate Staff role | None |

## Ticketing

| Code | Status | When | Details |
|---|---|---|---|
| `sales_closed` | 409 | Reserving when sales are not open | None |
| `seats_unavailable` | 409 | Some of the seats are reserved or sold. Nothing is reserved | `{ "seats": [{ "seatId", "section", "row", "number" }] }` |
| `seat_limit_exceeded` | 409 | The customer would hold more than 6 seats for the event | `{ "remaining": 2 }` |
| `reservation_expired` | 409 | Paying after the reservation ended | None |
| `payment_failed` | 409 | The gateway declined the payment. The reservation stays; try again | None |
| `order_state_invalid` | 409 | Releasing a reservation that is paid, being paid or ended | `{ "state": "Confirmed" }` |

A payment that the gateway has not answered returns `202` with `{ "status": "Charging" }`, not an error.

`GET /api/orders/{id}/tickets.pdf` answers `order_state_invalid` (409) for an order without tickets and 404 for another customer's order.

`POST /api/orders/{id}/cancellation`:

| Code | Status | When | Details |
|---|---|---|---|
| `cancellation_window_closed` | 409 | Less than 48 hours before the event. The title names the deadline | `{ "deadline": "..." }` |
| `order_state_invalid` | 409 | The order is not confirmed (including already cancelled) | `{ "state": "Cancelled" }` |

`POST /api/orders/{id}/payment` also answers `event_cancelled` (409) when the event was cancelled.
`GET /api/my/events/{id}/cancellation` answers 404 for another organizer's event and for an event that was not cancelled.

## Waitlist

| Code | Status | When |
|---|---|---|
| `event_not_sold_out` | 409 | Joining while seats are still available |
| `already_on_waitlist` | 409 | Joining twice |
| `seat_limit_exceeded` | 409 | Seats wanted plus seats already held pass 6. Details: `{ "remaining": 2 }` |
| `sales_closed` | 409 | Sales are not open |

## Check-in

`POST /api/events/{id}/check-ins` with `{ "code": "...", "gate": "North" }`. Gate staff only, and only for events they are assigned to (otherwise 403 `forbidden`). 200 admits the ticket. Every refusal is a 409 and is recorded:

| Code | When | Details |
|---|---|---|
| `ticket_not_found` | The code matches no ticket | None |
| `ticket_wrong_event` | The ticket is for another event | `{ "eventTitle": "..." }` |
| `ticket_invalid` | The order was cancelled or refunded, or the event was cancelled | `{ "reason": "ticket_cancelled" }` or `{ "reason": "event_cancelled" }` |
| `ticket_already_used` | The ticket was admitted before | `{ "firstScanAt": "...", "firstGate": "North" }` |
| `outside_check_in_window` | Earlier than 2 hours before the start, or after the end | `{ "opensAt": "...", "closesAt": "..." }` |

`GET /api/my/events/{id}/attendance` (organizer) answers 404 for another organizer's event. `GET /api/my/gate-events` (gate staff) lists the events they can still scan for.
