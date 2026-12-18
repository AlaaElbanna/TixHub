# 0007 - Angular front end in the same repository

- Status: Accepted
- Date: 2026-12-15

## Context

The SRS lists a user interface as out of scope. A front end is added on top of what the
SRS asks for, so it must never replace a required deliverable: the API must stay usable
on its own, with its request collection and load tests.

The team already works with Angular 14 and 15, Angular Material and Bootstrap.

## Decision

| Point | Choice | Reason |
|---|---|---|
| Location | `web/` in this repository | One feature, API and screen, fits in one pull request and starts with the rest of the system |
| Version | Angular 22 | A new project should not start on an old version. It uses standalone components, signals and the built-in control flow (`@if`, `@for`) instead of NgModules and `*ngIf` |
| Component library | Angular Material | Already known to the team; has tables, forms and dialogs |
| When | A feature's screen is built after its API is finished and tested | The API is what the SRS assesses, so the front end never delays it |

During development the Angular dev server forwards API calls through a proxy, so the
front end and the API share one origin and the refresh-token cookie (decision 0006)
works without cross-origin settings.

Every API path starts with `/api`, and no screen path does. Without that split, a screen
such as `/admin/users` and an API path such as `/admin/users` look the same to the
server: opening the screen's address, or reloading it, reached the API and showed a 401.
`/health` stays outside `/api` because it is for the people and tools that run the system.

## Consequences

- Angular 22 differs from the versions the team uses at work; new concepts are explained
  as they appear.
- The one-command start must also build and serve the front end.
- Screens may lag behind the API by up to one feature.
