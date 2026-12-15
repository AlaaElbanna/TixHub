# 0001 - Modular monolith built from vertical slices

- Status: Accepted
- Date: 2026-12-15

## Context

TixHub must be split into clearly separated functional areas, and changing how one
area stores its data must not affect another (SRS section 5, Maintainability). The whole
system must also start locally with one command (Operability).

The difficulty is not spread evenly. Selling a seat twice and charging a customer twice
are the hard problems. Sending an email or showing a sales report is much simpler.

## Options for the whole system

| Option | For | Against |
|---|---|---|
| One application without modules | Simplest to start | All areas share one model and one `DbContext` |
| Microservices | Strongest separation | Network and deployment cost with no need for it here |
| **Modular monolith** | Clear boundaries, one application to run | Boundaries need discipline and tests |

## Options for the inside of a module

| Option | For | Against |
|---|---|---|
| Clean Architecture layers in every module | The compiler keeps business rules away from the database and HTTP | Nearly empty layers in simple modules; one change touches several projects |
| Clean layers only in complex modules | Strong protection where the rules are | Two shapes to learn |
| **Vertical slices in every module** | One shape; everything for a feature sits in one folder | Rules can drift into handlers unless the domain model holds them |

## Options for where a module lives

| Option | For | Against |
|---|---|---|
| Folders inside `TixHub.Api` | One project, fastest start | Any class can use any other; only tests guard the boundaries |
| **A project per module, plus a `Contracts` project** | The compiler stops a module reaching another's data; `internal` hides a module's insides; `Contracts` avoids circular references | More project files |

## Decision

Build one application made of modules. Every module has the same shape: one project
organised by feature, plus a `Contracts` project.

```
Modules/Ticketing/
  TixHub.Ticketing/
    Domain/            Entities and value objects that hold the business rules
    ReserveSeats/      One folder per feature: endpoint, request, handler, validator
    CancelOrder/
    Data/              DbContext, configurations, migrations
  TixHub.Ticketing.Contracts/
```

Modules: Identity, Catalog, Ticketing, Payments, Notifications, Reporting.
Check-in (F13) is optional and will be decided in milestone 5.

Rules for every module:

- Each feature has its own folder. Slices do not call each other's handlers.
- A module references only the `Contracts` of other modules.
- A module owns its database schema. No module reads another module's tables.
- Business rules live in the entities of the `Domain` folder, for example
  `order.Cancel(now)`, not in handlers. A handler loads, calls one domain method,
  and saves.
- Code in the `Domain` folder does not use EF Core, ASP.NET Core or the message broker.
- Reads use direct, no-tracking projections into the response. No generic repository.

A module with no real rules, such as Notifications, may have no `Domain` folder.

## Consequences

- A feature is added or removed by adding or removing one folder.
- Nothing in the compiler stops `Domain` code from using EF Core, because it shares a
  project with `Data`. Architecture tests must check this rule, and the rule that
  modules reference only each other's `Contracts`, once there are two modules.
- If a module's rules grow too large for one project, its `Domain` folder can move to a
  project of its own without changing other modules.
- Ticketing needs its own copy of seat and price data from Catalog before sales open.
