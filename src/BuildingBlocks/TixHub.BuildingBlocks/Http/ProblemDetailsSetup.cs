using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace TixHub.BuildingBlocks.Http;

/// <summary>
/// Gives every error response the same shape, including the ones ASP.NET Core writes itself
/// (401, 403, 404, unhandled exceptions). See docs/decisions/0005-errors.md.
/// </summary>
public static class ProblemDetailsSetup
{
    public static IServiceCollection AddTixHubProblemDetails(this IServiceCollection services) =>
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            var status = problem.Status ?? context.HttpContext.Response.StatusCode;

            problem.Type = null;
            problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

            if (!problem.Extensions.ContainsKey("code"))
            {
                (problem.Extensions["code"], problem.Title) = status switch
                {
                    StatusCodes.Status401Unauthorized => ("unauthorized", "You need to sign in"),
                    StatusCodes.Status403Forbidden => ("forbidden", "You are not allowed to do this"),
                    StatusCodes.Status404NotFound => ("not_found", "Not found"),
                    < StatusCodes.Status500InternalServerError => ("bad_request", "The request is not valid"),
                    _ => ("internal_error", "Something went wrong"),
                };
            }

            // Never send exception messages or stack traces to the client.
            problem.Detail = null;
            problem.Extensions.Remove("exception");
        });

    public static IApplicationBuilder UseTixHubProblemDetails(this IApplicationBuilder app) =>
        app.UseExceptionHandler().UseStatusCodePages();
}
