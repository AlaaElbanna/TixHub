# 0013 - Waitlist (milestone 4, F10)

- Status: Accepted
- Date: 2026-12-17

## Decisions

1. **An offer is a reservation.** When seats are free and a customer is next in line, they get an order in `PendingPayment`
   with seat claims held for 15 minutes (BR-8), so the existing database rule (one claim per seat) keeps the seats for them. Paying,
   the countdown and expiry reuse the existing code. Offered seats count towards the customer's six.
2. **Joining.** `POST /api/events/{id}/waitlist` with `seats` (1 to 6) and `acceptFewer`. Only a sold-out event with open sales
   (`event_not_sold_out`), within the six-seat limit (`seat_limit_exceeded`), once at a time (`already_on_waitlist`, a filtered unique
   index on active entries). Leaving is possible at any time; leaving an offer gives its seats to the next in line.
3. **Order of service.** First come, first served among those who can be served now (`JoinedAt`). Someone who needs more seats
   than are free keeps their place and the next in line is looked at. Rejected: strict first-in-line waiting (free seats stay idle).
4. **Accept fewer.** A customer who accepts fewer is offered what is free (at least one seat, within their limit). After a
   partly bought offer they stay in line, in the same place, for the seats still wanted. An offer that is not paid ends that
   entry (`Expired`); the customer can join again at the end of the line.
5. **Seats offered.** The largest group together in one row, otherwise the first free seats. The price is fixed at the offer (BR-9).
6. **When offers are made.** At once after seats are freed in code we control (release, customer cancellation, expiry job) and every 10 seconds by a job as a
   safety net (it also catches offers that ended by the clock).
   **Known window:** between a seat being freed and the offer being made, a customer who reserves quickly may take the seat first. Giving
   the waitlist absolute priority would add a rule to every reservation, so it was left out.
7. **Email.** One email per offer (`WaitlistOffer:{orderId}`) with the number of seats, the time they are held until and a link to pay.
8. **Event cancelled.** Waiting and offered entries are closed; the offers' unpaid reservations expire.
