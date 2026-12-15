# 0002 - SQL Server as the database

- Status: Accepted
- Date: 2026-12-15

## Context

Every module owns a schema in one database (decision 0001). The database must:

- stop a seat from being sold twice under load (BR-1, NFR-2),
- keep orders, payments and pending messages safe across restarts (NFR-4),
- start with the rest of the system from one command on a reviewer's fresh clone
  (Operability).

## Options

| Option | For | Against |
|---|---|---|
| **SQL Server** | The team already knows it well; full EF Core support; schemas, row locks and filtered unique indexes | Large container image that needs about 2 GB of memory; no official image for ARM machines such as recent Macs |
| PostgreSQL | Small container image; runs on any machine | New to the team; small differences in naming and SQL |

Both can enforce every rule TixHub needs.

## Decision

Use SQL Server, through EF Core, with one schema per module.

## Consequences

- Development can use the SQL Server already installed locally. The one-command start
  will run SQL Server in a container next to the application.
- A reviewer on an ARM machine may not be able to run the SQL Server image. Check the
  reviewer's machine before the milestone 1 demo. If it cannot run, give the demo from
  our own machine and say so in the README.
- Integration tests run against a real SQL Server, not an in-memory database.
