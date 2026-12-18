# TixHub

An online platform where organizers sell tickets to events and customers buy them.

## Run

Requires the .NET 10 SDK, Node.js 22.22+, 24.15+ or 26+, and SQL Server on `localhost`
reached with Windows sign-in. The API creates the `TixHub` database at start-up.

Start the API:

```
dotnet run --project src/TixHub.Api --launch-profile http
```

**One command:** `./start.ps1` starts both simulators, the API and the web app. Or start them one by one:

Start the payment gateway simulator in another terminal (the API expects it at http://localhost:5290):

```
dotnet run --project src/Simulators/TixHub.PaymentSimulator --launch-profile http
```

Start the messaging simulator (the API expects it at http://localhost:5291):

```
dotnet run --project src/Simulators/TixHub.MessagingSimulator --launch-profile http
```

Start the front end in a second terminal (the first time, run `npm install` in `web` first):

```
cd web
npm start
```

Then open http://localhost:4200. The first administrator is created at start-up. Its email
is in `src/TixHub.Api/appsettings.Development.json`; its password is not in the repository.
Set it once on your machine, before the first start (it is kept in your user profile, not in the project):

```
dotnet user-secrets set "Identity:Admin:Password" "<a password of your choice>" --project src/TixHub.Api
```

The password needs 8 or more characters with upper and lower case letters and a digit. Without it,
no administrator is created and the API logs a warning.

## Test

```
dotnet test
```

The integration tests create a SQL Server database for each run and delete it afterwards.

```
cd web
npm test -- --watch=false
```

## API

| Method and path | Who | What |
|---|---|---|
| `POST /api/auth/register` | Anyone | Creates an account with the Customer role |
| `POST /api/auth/login` | Anyone | Returns an access token and sets the refresh cookie |
| `POST /api/auth/refresh` | Holder of the refresh cookie | Returns a new access token and replaces the cookie |
| `DELETE /api/auth/refresh` | Anyone | Logs out: revokes the refresh token and clears the cookie |
| `GET /api/admin/users?email=` | Administrator | Finds users by part of their email |
| `POST /api/admin/users/{id}/roles` | Administrator | Grants the Organizer or GateStaff role |
| `POST /api/venues`, `GET /api/venues`, `GET /api/venues/{id}` | Organizer | Creates and reads their own venues |
| `PUT /api/venues/{id}/layout` | Organizer | Replaces the seat layout (send the current `version`) |
| `POST /api/events`, `PUT /api/events/{id}` | Organizer | Creates and edits an event (details and times can change after sales open, within limits) |
| `PUT /api/events/{id}/ticket-categories` | Organizer | Sets prices and the rows each category covers |
| `POST /api/events/{id}/publish`, `PUT /api/events/{id}/sales-opening` | Organizer | Publishes and sets when sales open |
| `POST /api/events/{id}/cancel` | Organizer | Cancels the event |
| `POST`, `GET`, `DELETE /api/events/{id}/gate-staff` | Organizer | Assigns gate staff by email |
| `GET /api/my/events`, `GET /api/my/events/{id}` | Organizer | Their events, including drafts |
| `GET /api/events` | Anyone | Upcoming events; `city`, `category`, `from`, `to`, `page`, `pageSize` |
| `GET /api/events/{id}`, `GET /api/events/{id}/seat-map` | Anyone | Details, current prices and seats |
| `POST /api/events/{id}/reservations` | Customer | Reserves up to 6 seats for 10 minutes |
| `DELETE /api/reservations/{orderId}` | Customer | Releases a reservation |
| `POST /api/orders/{id}/payment` | Customer | Pays (200 when settled, 202 while the gateway has not answered) |
| `POST`, `GET`, `DELETE /api/events/{id}/waitlist` | Customer | Joins (with `seats` and `acceptFewer`), follows and leaves the waitlist of a sold-out event |
| `POST /api/events/{id}/check-ins` | Gate staff | Scans a ticket (`code`, `gate`): admits it once, or refuses with the reason |
| `GET /api/my/gate-events` | Gate staff | The events the staff member is assigned to |
| `GET /api/my/events/{id}/attendance` | Organizer | Live attendance: admitted of valid tickets, refused scans, admitted per gate |
| `GET /api/orders`, `GET /api/orders/{id}` | Customer | Their orders |
| `GET /api/tickets`, `GET /api/tickets/{id}/qr` | Customer | Their tickets, and a QR image |
| `POST /api/orders/{id}/cancellation` | Customer | Cancels a confirmed order up to 48 hours before the event; refunds 90% |
| `GET /api/orders/{id}/tickets.pdf` | Customer | The tickets of an order as a PDF |
| `GET /api/my/events/{id}/sales` | Organizer | Tickets sold and revenue per category and per day |
| `GET /api/my/events/{id}/cancellation`, `POST .../cancellation/retry` | Organizer | Refund progress of a cancelled event, and a retry of the failed refunds |
| `GET /health` | Anyone | Answers `Healthy` |

Errors and their codes are listed in [docs/errors.md](docs/errors.md).

## Structure

| Path | Content |
|---|---|
| `src/TixHub.Api` | The application's starting point |
| `src/BuildingBlocks` | Small shared pieces: results, validation, error responses |
| `src/Modules/<Module>` | One module: a project with its features, and a `Contracts` project |
| `tests` | Integration tests against a real SQL Server |
| `web` | The Angular front end |
| `docs/decisions` | Design decisions and the reasons behind them |

See [decision 0001](docs/decisions/0001-modular-monolith.md) for how modules are built.

## Load tests

The load tool is in `tests/TixHub.LoadTests`; results and how to repeat them are in [docs/load-tests.md](docs/load-tests.md).

The restart tests (NFR-4) are described in [docs/restart-tests.md](docs/restart-tests.md).
