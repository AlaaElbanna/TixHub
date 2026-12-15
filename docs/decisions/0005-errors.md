# 0005 - Problem details for errors, results inside handlers

- Status: Accepted
- Date: 2026-12-15

## Context

The SRS asks for clear rejections in many places: a reservation names the seats that are
not available, a late cancellation gives the deadline, a refused state change gives the
reason. Some failures are frequent and expected: when 100 customers reserve the same
seat, 99 are refused (NFR-2). Every request must also be traceable through the logs
(Traceability).

Two questions:

1. What does an error look like to the client?
2. How does a handler report that it failed?

## Options for the response

| Option | For | Against |
|---|---|---|
| **Problem details (RFC 9457), built into ASP.NET Core** | Standard shape; correct status codes | Needs a stable code so clients can tell errors apart |
| An envelope like `{ data, isSuccess, errorCode }` | Familiar | Status 200 even on failure; tools and load tests cannot see errors |

## Options for the handler

| Option | For | Against |
|---|---|---|
| **A result type** | Expected failures are part of the return type and cannot be ignored | Slightly more code in each handler |
| Exceptions | Shorter code | Costly when frequent; the failure path is hidden |

## Decision

Handlers and domain methods return a result for expected failures. An expected failure
has a code, a title and optional details. Exceptions are kept for unexpected problems,
such as a lost database connection.

The API turns every failure into a problem details response with these fields:

| Field | Always present | Meaning |
|---|---|---|
| `status` | Yes | HTTP status code |
| `code` | Yes | Stable error code; clients decide on this field |
| `title` | Yes | Short message that can be shown to a user |
| `traceId` | Yes | Identifier of the request in the logs |
| `details` | No | Extra data; its shape is fixed for each code |

```json
{
  "status": 409,
  "code": "seats_unavailable",
  "title": "Some seats are not available",
  "traceId": "00-4bf9...",
  "details": { "unavailableSeats": ["A-12", "A-13"] }
}
```

Every code and the shape of its `details` are listed in [errors.md](../errors.md).
An unexpected exception becomes status 500 with code `internal_error`, and its message
and stack trace are never sent to the client.

## Consequences

- A client can handle the codes it knows and show `title` for any other code, so adding
  a code does not break older clients.
- Changing the shape of `details` for an existing code is a breaking change.
- Each new feature adds its codes to `errors.md`.
