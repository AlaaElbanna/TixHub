using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Authorization;
using TixHub.BuildingBlocks.Http;
using TixHub.BuildingBlocks.Messaging;
using TixHub.BuildingBlocks.Validation;
using TixHub.Catalog;
using TixHub.Identity;
using TixHub.Payments;
using TixHub.Reporting;
using TixHub.Notifications;
using TixHub.Ticketing;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTixHubProblemDetails();
builder.Services.AddHealthChecks();

builder.Services.AddMediatR(config =>
{
    config.RegisterServicesFromAssembly(typeof(IdentityModule).Assembly);
    config.RegisterServicesFromAssembly(typeof(CatalogModule).Assembly);
    config.RegisterServicesFromAssembly(typeof(TicketingModule).Assembly);
    config.RegisterServicesFromAssembly(typeof(ReportingModule).Assembly);
    config.AddOpenBehavior(typeof(ValidationBehavior<,>));
});

builder.Services.AddIdentityModule(builder.Configuration, builder.Environment);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddTicketingModule(builder.Configuration);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddReportingModule(builder.Configuration);
builder.Services.AddTixHubMessaging(builder.Configuration);

if (builder.Configuration.GetValue("Jobs:Enabled", true))
{
    var connectionString = builder.Configuration.GetConnectionString("TixHub");
    builder.Services.AddHangfire(hangfire => hangfire
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UseSqlServerStorage(connectionString, new SqlServerStorageOptions { SchemaName = "hangfire" }));
    builder.Services.AddHangfireServer();
}

// Every endpoint needs a signed-in user unless it opts out with AllowAnonymous (F1).
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

app.UseTixHubProblemDetails();
app.UseCatalogDashboard(); // Before authorization: it has its own local-only check.
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapIdentityEndpoints();
app.MapCatalogEndpoints();
app.MapTicketingEndpoints();
app.MapReportingEndpoints();

await app.InitializeIdentityAsync();
await app.InitializePaymentsAsync();
await app.InitializeTicketingAsync();
await app.InitializeNotificationsAsync();
await app.InitializeReportingAsync();
await app.InitializeCatalogAsync();

app.Run();

public partial class Program;
