using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TixHub.Payments.Contracts;

namespace TixHub.Payments;

/// <summary>The only public entry point of the Payments module.</summary>
public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TixHub")
            ?? throw new InvalidOperationException("Connection string 'TixHub' is missing.");

        services.AddDbContext<PaymentsDb>(options => options.UseSqlServer(connectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PaymentsDb.Schema)));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IPayments, PaymentsService>();
        services.AddHttpClient<IPaymentGateway, HttpPaymentGateway>(http =>
        {
            http.BaseAddress = new Uri(configuration["Payments:GatewayUrl"] ?? "http://localhost:5290/");
            // Leaves room to answer the customer within 6 seconds (NFR-7).
            http.Timeout = TimeSpan.FromSeconds(configuration.GetValue("Payments:TimeoutSeconds", 5.5));
        });

        return services;
    }

    public static async Task InitializePaymentsAsync(this IApplicationBuilder app)
    {
        await using var scope = app.ApplicationServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PaymentsDb>().Database.MigrateAsync();
    }
}
