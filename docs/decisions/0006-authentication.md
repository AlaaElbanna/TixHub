# 0006 - ASP.NET Core Identity with JWT access tokens

- Status: Accepted
- Date: 2026-12-15

## Context

Every endpoint except event browsing needs a signed-in user (F1). There are four roles:
Customer, Organizer, Gate Staff and Administrator. Passwords must never be stored in a
readable form, and users may only read and change data they own or are assigned to
(Security).

The API is used by an Angular front end, by the request collection and by load tests.

## Options

| Option | For | Against |
|---|---|---|
| **ASP.NET Core Identity, with our own endpoints that issue JWTs** | Identity handles password hashing, lockout and roles; JWTs work the same for Angular, the request collection and load tests | More code: login and refresh |
| Identity with its built-in endpoints (`MapIdentityApi`) | Register, login and refresh ready at once | Tokens are not JWTs; fixed endpoint shapes; hard to add fields at registration |
| An external identity server such as Keycloak | Mature and complete | Needs containers, which are not available yet; heavy for this project |

## Decision

The Identity module uses ASP.NET Core Identity, in its own `identity` schema, for users,
password hashing, lockout and roles. It issues its own tokens:

| Token | Lifetime | Where the client keeps it |
|---|---|---|
| Access token (JWT, signed) | 15 minutes | In memory only; sent as `Authorization: Bearer` |
| Refresh token (random value) | 7 days | In an `HttpOnly`, `Secure`, `SameSite=Strict` cookie that only the refresh endpoint receives |

- The database stores only a hash of each refresh token. Each refresh replaces the old
  token with a new one; a token that is used twice revokes all of that user's tokens.
- Logging out is `DELETE /api/auth/refresh`. It sits on the refresh path because the browser
  sends the cookie to that path only. It revokes the token and clears the cookie.
- The access token carries the user's id and roles. Other modules read the user id from
  it and never call Identity to check a token.
- The signing key comes from configuration (user secrets in development), never from
  source control.
- The first administrator is created at start-up from configuration.

Authorization has two kinds of checks:

| Kind | Example | Where |
|---|---|---|
| By role | Only an Organizer can create a venue | On the endpoint, with a role policy |
| By ownership or assignment | An Organizer edits only their own venues; Gate Staff scan only for events they are assigned to | In the handler, because it needs to know who owns the data |

## Consequences

- No password or security code is written by hand; Identity provides it.
- A signed-in user keeps their roles for up to 15 minutes after a change, until the next
  refresh.
- Angular needs an interceptor that adds the access token and refreshes it when it
  expires.
- Every ownership rule needs a negative test: another user's request is refused.
