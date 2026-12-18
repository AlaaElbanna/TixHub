using TixHub.Catalog.AssignGateStaff;
using TixHub.Catalog.CancelEvent;
using TixHub.Catalog.ChangeSalesOpening;
using TixHub.Catalog.CreateEvent;
using TixHub.Catalog.CreateVenue;
using TixHub.Catalog.GetEvent;
using TixHub.Catalog.GetMyEvent;
using TixHub.Catalog.GetSeatMap;
using TixHub.Catalog.GetVenue;
using TixHub.Catalog.ListEvents;
using TixHub.Catalog.ListGateEvents;
using TixHub.Catalog.ListGateStaff;
using TixHub.Catalog.ListMyEvents;
using TixHub.Catalog.ListMyVenues;
using TixHub.Catalog.PublishEvent;
using TixHub.Catalog.RemoveGateStaff;
using TixHub.Catalog.SetLayout;
using TixHub.Catalog.SetTicketCategories;
using TixHub.Catalog.UpdateEvent;
using Hangfire;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TixHub.Catalog.Scheduling;
using TixHub.Catalog.Contracts;
using TixHub.Identity.Contracts;

namespace TixHub.Catalog;

/// <summary>The only public entry point of the Catalog module.</summary>
public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TixHub")
            ?? throw new InvalidOperationException("Connection string 'TixHub' is missing.");

        services.AddDbContext<CatalogDb>(options => options.UseSqlServer(connectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", CatalogDb.Schema)));

        services.Configure<CatalogOptions>(configuration.GetSection(CatalogOptions.Section));
        services.TryAddSingleton(TimeProvider.System);
        services.AddHybridCache();
        services.AddValidatorsFromAssembly(typeof(CatalogModule).Assembly, includeInternalTypes: true);
        services.AddScoped<EventTimesJob>();
        services.AddScoped<Outbox.OutboxJob>();
        services.AddScoped<ICatalogSales, CatalogSales>();
        services.AddScoped<ICatalogEvents, CatalogEvents>();


        return services;
    }

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var venues = app.MapGroup("/api/venues").WithTags("Venues")
            .RequireAuthorization(p => p.RequireRole(Roles.Organizer));
        CreateVenueEndpoint.Map(venues);
        ListMyVenuesEndpoint.Map(venues);
        GetVenueEndpoint.Map(venues);
        SetLayoutEndpoint.Map(venues);

        var events = app.MapGroup("/api/events").WithTags("Event management")
            .RequireAuthorization(p => p.RequireRole(Roles.Organizer));
        CreateEventEndpoint.Map(events);
        UpdateEventEndpoint.Map(events);
        SetTicketCategoriesEndpoint.Map(events);
        PublishEventEndpoint.Map(events);
        ChangeSalesOpeningEndpoint.Map(events);
        CancelEventEndpoint.Map(events);
        AssignGateStaffEndpoint.Map(events);
        ListGateStaffEndpoint.Map(events);
        RemoveGateStaffEndpoint.Map(events);

        var mine = app.MapGroup("/api/my").WithTags("Event management")
            .RequireAuthorization(p => p.RequireRole(Roles.Organizer));
        ListMyEventsEndpoint.Map(mine);
        GetMyEventEndpoint.Map(mine);

        var gate = app.MapGroup("/api/my").WithTags("Event management")
            .RequireAuthorization(p => p.RequireRole(Roles.GateStaff));
        ListGateEventsEndpoint.Map(gate);

        // Browsing events is the only thing a visitor may do without signing in (F1).
        var browse = app.MapGroup("/api/events").WithTags("Browse").AllowAnonymous();
        ListEventsEndpoint.Map(browse);
        GetEventEndpoint.Map(browse);
        GetSeatMapEndpoint.Map(browse);

        return app;
    }

    /// <summary>The job dashboard at /hangfire. Hangfire answers requests from this machine only.</summary>
    public static IApplicationBuilder UseCatalogDashboard(this IApplicationBuilder app)
    {
        if (JobsEnabled(app.ApplicationServices.GetRequiredService<IConfiguration>()))
        {
            app.UseHangfireDashboard("/hangfire");
        }

        return app;
    }

    /// <summary>Applies migrations and registers the recurring job.</summary>
    public static async Task InitializeCatalogAsync(this IApplicationBuilder app)
    {
        await using var scope = app.ApplicationServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CatalogDb>().Database.MigrateAsync();

        if (JobsEnabled(scope.ServiceProvider.GetRequiredService<IConfiguration>()))
        {
            scope.ServiceProvider.GetRequiredService<IRecurringJobManager>().AddOrUpdate<EventTimesJob>(
                EventTimesJob.Id, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
                scope.ServiceProvider.GetRequiredService<IRecurringJobManager>().AddOrUpdate<Outbox.OutboxJob>(
                    Outbox.OutboxJob.Id, job => job.RunAsync(CancellationToken.None), "*/10 * * * * *");
        }
    }

    private static bool JobsEnabled(IConfiguration configuration) => configuration.GetValue("Jobs:Enabled", true);
}
