# 0003 - MediatR 12 for commands, queries and in-process events

- Status: Accepted
- Date: 2026-12-15

## Context

Every feature is a slice with its own request and handler (decision 0001). Something has
to carry a request from the endpoint to its handler, run shared steps around every
handler (validation, logging), and publish in-process domain events to the handlers that
react to them.

## Options

| Option | For | Against |
|---|---|---|
| **MediatR 12.5** | The team already knows it; Apache-2.0 | No longer updated, not even for security fixes; a missing handler is found only at run time |
| MediatR 13 and later | Maintained | Reciprocal Public License 1.5, or a commercial license from Lucky Penny Software |
| Mediator (Martin Othamar) | Same shape as MediatR; MIT; a missing handler fails the build | New to the team |
| No mediator | Simplest path; endpoint calls the handler directly | Event publishing and shared steps written by hand |

## Decision

Use MediatR 12.5.0, the last version under Apache-2.0.

- The version is pinned at `12.5.0`. Moving past version 12 needs a new decision,
  because later versions change the license.
- Commands and queries are separate request types. Domain events are notifications
  published in-process; events that leave a module go through the message broker, not
  through MediatR.

## Consequences

- MediatR 12 receives no fixes. If a security problem is found in it, replace it with
  Mediator, which has the same shape.
- A request without a handler fails only when it is sent. A test must check that every
  request type has exactly one handler.
- Shared steps such as validation are pipeline behaviors, written once. Keep them few;
  each one runs around every request.
