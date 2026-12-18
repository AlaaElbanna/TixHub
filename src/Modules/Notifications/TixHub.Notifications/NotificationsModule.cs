using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TixHub.BuildingBlocks.Messaging;

namespace TixHub.Notifications;

/// <summary>The only public entry point of the Notifications module.</summary>
public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TixHub")
            ?? throw new InvalidOperationException("Connection string 'TixHub' is missing.");

        services.AddDbContext<NotificationsDb>(options => options.UseSqlServer(connectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsDb.Schema)));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<NotificationWriter>();
        services.AddScoped<NotificationJobs>();
        services.AddScoped<NotificationSender>();
        services.AddScoped<IMessageHandler, OrderConfirmedHandler>();
        services.AddScoped<IMessageHandler, EventTimeChangedHandler>();
        services.AddScoped<IMessageHandler, OrderCancelledHandler>();
        services.AddScoped<IMessageHandler, WaitlistOfferedHandler>();
        services.AddHttpClient<IMessageProvider, HttpMessageProvider>(http =>
        {
            http.BaseAddress = new Uri(configuration["Notifications:ProviderUrl"] ?? "http://localhost:5291/");
            http.Timeout = TimeSpan.FromSeconds(10);
        });
        return services;
    }

    public static async Task InitializeNotificationsAsync(this IApplicationBuilder app)
    {
        await using var scope = app.ApplicationServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<NotificationsDb>().Database.MigrateAsync();

        if (scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue("Jobs:Enabled", true))
        {
            var jobs = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
            jobs.AddOrUpdate<NotificationJobs>("notifications-remind", j => j.RemindAsync(CancellationToken.None), Cron.Minutely());
            jobs.AddOrUpdate<NotificationJobs>("notifications-send", j => j.SendAsync(CancellationToken.None), "*/10 * * * * *");
        }
    }
}
