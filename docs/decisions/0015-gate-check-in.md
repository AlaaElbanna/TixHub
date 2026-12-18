# 0015. Gate check-in (F13)

- Status: Accepted

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Admitting once | One conditional update: `UPDATE Tickets SET AdmittedAt ... WHERE Id = @id AND AdmittedAt IS NULL AND InvalidatedAt IS NULL`. One row changed means admitted | Two gates at the same moment: only one changes the row, no lock, no wait (same idea as the seat claims in NFR-2) |
| Where | Ticketing module: tickets and scans live there | Catalog is asked only who is assigned (`ICatalogEvents.GetForGateAsync`) |
| Who | Role GateStaff, assigned to the event in the URL. Not assigned: 403 and nothing is recorded | SRS 1.3: staff scan only their own events |
| Other-event tickets | `ticket_wrong_event` | The scan is for one event (`/api/events/{id}/check-ins`) |
| Refusals | 409 with a code, as in decision 0005 | One shape for all errors; the gate screen decides on the code |
| When | From 2 hours before the start until the event ends (`outside_check_in_window`) | Our own limit, not in the SRS |
| Record | Table `TicketScans`: every attempt by an assigned staff member, with time, gate (free text, up to 60 characters), staff member, result and reason | The SRS has no gate entity |
| Attendance | Counted from the tickets and scans when asked (organizer only) | No lag at all, so the 10-second limit is met; the web page asks every 5 seconds |
| Camera | The gate page can read the QR with the device camera (back camera first), using jsQR (Apache-2.0, loaded only on that page, about 27 KB compressed). Typing the code still works | One decoder gives the same result in every browser; the built-in `BarcodeDetector` is missing in most desktop browsers |
| Camera repeats | A code is sent once while it stays in view, and again only after it was out of view for 1.5 seconds. Nothing is read while a scan waits for its answer | The camera sees one ticket many times a second, and every request is recorded as a scan attempt |

## Order of checks

Unknown code, other event, event cancelled or ticket cancelled, already used, outside the window, then the update.
The last step is also where a lost race is found: when the update changes 0 rows, the ticket is read again and the answer is
`ticket_already_used` (with the first scan) or `ticket_invalid`.

## Known limits

- A scan by someone not assigned leaves no record (we do not know which event it is for in a way we trust).
- Check-in does not work offline.
- A ticket admitted and then refunded stays admitted; the refund still happens (the SRS does not say otherwise).

## Tests

`CheckInTests`: admit once and name the first scan; 12 gates at the same moment admit exactly once; unknown, wrong-event,
cancelled and cancelled-event tickets; the window; staff who are not assigned; attendance of the right organizer only;
the gate staff event list. Load: `scan` in `tests/TixHub.LoadTests` (NFR-10, see `docs/load-tests.md`).

## Camera notes

- The browser allows the camera only on `localhost` or an https page, so a real deployment needs https.
- Checked: the decoder reads a real ticket code from pixels (unit test), the repeat rule (unit test), and a run in the
  browser with a simulated camera stream showing real ticket QR images (admit, "already used" once, second ticket admitted;
  the server recorded 2 admitted and 1 refused although the first ticket stayed in view for 6 seconds; stopping the camera
  releases it). Not checked: a real phone or laptop camera, low light, a cracked screen or a QR shown on another phone.
