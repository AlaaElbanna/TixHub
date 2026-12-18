using FluentValidation;
using MediatR;
using TixHub.BuildingBlocks.Results;

namespace TixHub.BuildingBlocks.Validation;

/// <summary>
/// Runs the validators of a request before its handler. A request that fails validation
/// never reaches the handler. See docs/decisions/0004-fluentvalidation.md.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
    where TResponse : IFailable<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (!validators.Any())
        {
            return await next();
        }

        var context = new ValidationContext<TRequest>(request);
        var results = await Task.WhenAll(validators.Select(v => v.ValidateAsync(context, cancellationToken)));

        var fieldErrors = results
            .SelectMany(r => r.Errors)
            .GroupBy(f => ToCamelCase(f.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).Distinct().ToArray());

        return fieldErrors.Count == 0
            ? await next()
            : TResponse.Failure(Error.Validation(fieldErrors));
    }

    private static string ToCamelCase(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
