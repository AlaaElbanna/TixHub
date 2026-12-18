using Microsoft.AspNetCore.Http;
using TixHub.BuildingBlocks.Results;

namespace TixHub.BuildingBlocks.Http;

/// <summary>Turns failed results into problem details responses. See docs/decisions/0005-errors.md.</summary>
public static class ResultHttpExtensions
{
    public static IResult ToProblem(this Error error)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };
        if (error.Details is not null)
        {
            extensions["details"] = error.Details;
        }

        return Microsoft.AspNetCore.Http.Results.Problem(
            statusCode: StatusCodeFor(error.Type),
            title: error.Title,
            extensions: extensions);
    }

    public static IResult ToProblem(this Result result) =>
        result.IsSuccess
            ? throw new InvalidOperationException("A successful result is not a problem.")
            : result.Error.ToProblem();

    private static int StatusCodeFor(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status500InternalServerError,
    };
}
