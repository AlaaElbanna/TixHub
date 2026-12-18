using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using TixHub.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TixHub.Identity.Data;

namespace TixHub.IntegrationTests;

/// <summary>Runs the real API against a real SQL Server database that exists only for this test run.</summary>
public sealed class TixHubFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@tests.local";
    public const string AdminPassword = "Test-Admin-2026";

    private readonly string _database = $"TixHub_Tests_{Guid.NewGuid():N}";

    public TestClock Clock { get; } = new();

    internal FakeGateway Gateway { get; } = new();

    internal FakeProvider Provider { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:TixHub",
            $"Server=localhost;Database={_database};Integrated Security=true;TrustServerCertificate=true");
        builder.UseSetting("Jwt:SigningKey", "test-signing-key-that-is-long-enough-for-hmac-sha256");
        builder.UseSetting("Identity:Admin:Email", AdminEmail);
        builder.UseSetting("Identity:Admin:Password", AdminPassword);
        // Tests run the scheduled job themselves, at the time they choose.
        builder.UseSetting("Jobs:Enabled", "false");
        builder.ConfigureTestServices(services => services
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton<IPaymentGateway>(Gateway)
            .AddSingleton<TixHub.Notifications.IMessageProvider>(Provider));
    }

    /// <summary>A client that keeps no cookies, so each test controls exactly what it sends.</summary>
    public HttpClient NewClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false,
    });

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDb>().Database.EnsureDeletedAsync();
        }

        await DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<TixHubFactory>
{
    public const string Name = "api";
}
