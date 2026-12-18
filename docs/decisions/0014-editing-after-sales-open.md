# 0014. Editing an event after sales open

The SRS (US-3.5) allows editing only before sales open. Without more, the "new time" email
(decision 0010) could never be sent. This is an extension of the SRS.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| What can change | Title, description, category, start and end | Prices, categories and seats stay as buyers saw them (BR-9 fixes the price at reservation) |
| What stays locked | Ticket categories, prices, layout | `event_state_invalid` (409), as before |
| States | Published with sales open, On Sale, Sold Out, until the event starts | Cancelled, Completed and started events are closed (`event_state_invalid`) |
| New start | At least 48 hours from now, when the start changes | BR-5 closes cancelling 48 hours before the start; a move must not take that right from buyers |
| Same start | No notice rule | A new title or description is always fine |
| Refused start | 400 `validation_failed`, field `startsAt` | |
| Who | The organizer who owns the event; others get 404 | Same as before |

## What happens after a change

- `EventTimeChanged` is written in the same transaction as the change. Each confirmed order gets one
  "new time" email (key `TimeChanged:{message}:{order}`), so a repeated message sends nothing twice.
- A change within 24 hours of the new start replaces the reminder (the reminder row is Skipped).
- The sales close (BR-10) and the cancellation deadline (BR-5) are worked out from the stored start, so they move with it.
- The cached event details are cleared by the same change.
- Waitlist entries are not told: they hold no order.

## Not done

- No notice for a move later than the current start: the 48-hour rule applies to every new start.
  An organizer who wants to push an event that begins in under two days must cancel it instead.
- Pending (unpaid) reservations are not emailed; they see the new time on the order page.

## Tests

`After_sales_open_the_details_and_a_far_enough_start_can_change` (rules, locks, owner, cancelled) and
`Moving_an_event_after_sales_open_emails_only_its_buyers` (the email reaches the buyers of that event only).
