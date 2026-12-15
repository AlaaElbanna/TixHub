# TixHub

An online platform where organizers sell tickets to events and customers buy them.

## Run

Requires the .NET 10 SDK.

```
dotnet run --project src/TixHub.Api --launch-profile http
```

Then open http://localhost:5184/health. It answers `Healthy`.

## Structure

| Path | Content |
|---|---|
| `src/TixHub.Api` | The application's starting point |
| `docs/decisions` | Design decisions and the reasons behind them |

Modules are added under `src/Modules` as their features are built. See
[decision 0001](docs/decisions/0001-modular-monolith.md).
