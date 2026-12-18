namespace TixHub.BuildingBlocks.Results;

/// <summary>An expected failure. See docs/decisions/0005-errors.md and docs/errors.md.</summary>
/// <param name="Code">Stable code that clients decide on, for example "seats_unavailable".</param>
/// <param name="Title">Short message that can be shown to a user.</param>
/// <param name="Type">Kind of failure; decides the HTTP status.</param>
/// <param name="Details">Extra data. Its shape is fixed for each code.</param>
public sealed record Error(string Code, string Title, ErrorType Type, object? Details = null)
{
    public static Error Validation(IDictionary<string, string[]> fieldErrors) =>
        new("validation_failed", "Some fields are not valid", ErrorType.Validation, fieldErrors);

    public static Error NotFound(string title) => new("not_found", title, ErrorType.NotFound);

    public static Error Unauthorized(string code, string title) => new(code, title, ErrorType.Unauthorized);

    public static Error Forbidden(string title) => new("forbidden", title, ErrorType.Forbidden);

    public static Error Conflict(string code, string title, object? details = null) =>
        new(code, title, ErrorType.Conflict, details);
}

public enum ErrorType
{
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
}
