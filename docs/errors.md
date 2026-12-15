# Error codes

Every error response has `status`, `code`, `title` and `traceId`. Some codes add
`details`, always with the shape listed here. See
[decision 0005](decisions/0005-errors.md).

A client should handle the codes it knows and show `title` for any other code.

## Codes used by every module

| Code | Status | `details` |
|---|---|---|
| `validation_failed` | 400 | Field name → list of messages, for example `{ "email": ["Email is not valid"] }` |
| `unauthorized` | 401 | None |
| `forbidden` | 403 | None |
| `not_found` | 404 | None |
| `internal_error` | 500 | None |

Module codes are added here as each feature is built.
