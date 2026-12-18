using TixHub.Identity;
using System.Net;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class WiringTests(TixHubFactory factory)
{
    /// <summary>MediatR 12 finds a missing handler only at run time, so this test finds it first. See decision 0003.</summary>
    [Fact]
    public void Every_request_has_exactly_one_handler()
    {
        var requests = typeof(IdentityModule).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))
                .Select(i => typeof(IRequestHandler<,>).MakeGenericType(t, i.GetGenericArguments()[0])))
            .ToList();

        Assert.NotEmpty(requests);
        using var scope = factory.Services.CreateScope();
        Assert.All(requests, handler => Assert.Single(scope.ServiceProvider.GetServices(handler)));
    }

    [Fact]
    public async Task Health_needs_no_sign_in()
    {
        var response = await factory.NewClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
