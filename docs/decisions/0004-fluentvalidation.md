# 0004 - FluentValidation for request input

- Status: Accepted
- Date: 2026-12-15

## Context

Two kinds of checks happen on every request, and they belong in different places:

| Kind | Example | Where |
|---|---|---|
| Input shape | Email is well formed; an event ends after it starts | Before the handler runs |
| Business rule | At most 6 seats per customer per event; no cancellation within 48 hours of the event | In the entities of the `Domain` folder (decision 0001) |

This decision covers input shape only.

## Options

| Option | For | Against |
|---|---|---|
| **FluentValidation with a MediatR pipeline behavior** | Rules across fields are easy; runs for every request, even one that does not come from HTTP | One more package |
| Built-in .NET 10 validation (data annotations) | No package | Rules across fields are awkward; only runs for HTTP endpoints |
| Checks written inside each handler | Nothing new | Repeated code that is easy to forget |

## Decision

Use FluentValidation 12 (Apache-2.0).

- Each slice keeps its validator in its own folder, for example
  `Register/RegisterValidator.cs`.
- One MediatR pipeline behavior runs the validators of a request before its handler.
  A request that fails validation never reaches the handler.
- Validators check input shape only. They do not read the database and do not hold
  business rules.

## Consequences

- Handlers can trust that their input is well formed.
- A failed validation needs a response format that lists every field error. The error
  format is decided separately.
