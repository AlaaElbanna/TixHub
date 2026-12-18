using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TixHub.BuildingBlocks.Http;
using TixHub.BuildingBlocks.Messaging;
using TixHub.BuildingBlocks.Results;
using TixHub.Catalog.Contracts;
using TixHub.Identity.Contracts;

namespace TixHub.Reporting;

/// <summary>Counts a confirmed order into the per-category and per-day totals (F12).</summary>
/// <summary>Adds (sign 1) or takes away (sign -1) the lines of an order from the totals.</summary>
internal abstract class SalesCounter(ReportingDb db, IConfiguration configuration) : IMessageHandler
{
    private sealed record Line(Guid CategoryId, decimal Price);
    private sealed record Payload(Guid EventId, DateTimeOffset? ConfirmedAt, List<Line> Lines);

    public abstract string Type { get; }

    protected abstract int Sign { get; }

    public async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<Payload>(message.Payload, JsonSerializerOptions.Web)!;
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(payload.ConfirmedAt ?? DateTimeOffset.UtcNow, Reporting.Zone(configuration)).DateTime);

        for (var attempt = 0; ; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                if (await db.ProcessedMessages.AnyAsync(p => p.Id == message.Id, cancellationToken))
                {
                    return;
                }

                db.ProcessedMessages.Add(new ProcessedMessage { Id = message.Id });
                await db.SaveChangesAsync(cancellationToken);

                foreach (var group in payload.Lines.GroupBy(l => l.CategoryId))
                {
                    var (sold, revenue) = (Sign * group.Count(), Sign * group.Sum(l => l.Price));
                    // The increment happens in the database, so two orders at once both count.
                    var changed = await db.CategorySales
                        .Where(c => c.EventId == payload.EventId && c.CategoryId == group.Key)
                        .ExecuteUpdateAsync(s => s.SetProperty(c => c.Sold, c => c.Sold + sold)
                            .SetProperty(c => c.Revenue, c => c.Revenue + revenue), cancellationToken);
                    if (changed == 0)
                    {
                        db.CategorySales.Add(new CategorySales { EventId = payload.EventId, CategoryId = group.Key, Sold = sold, Revenue = revenue });
                        await db.SaveChangesAsync(cancellationToken);
                    }
                }

                var (total, money) = (Sign * payload.Lines.Count, Sign * payload.Lines.Sum(l => l.Price));
                var dayChanged = await db.DaySales.Where(d => d.EventId == payload.EventId && d.Day == day)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.Sold, d => d.Sold + total)
                        .SetProperty(d => d.Revenue, d => d.Revenue + money), cancellationToken);
                if (dayChanged == 0)
                {
                    db.DaySales.Add(new DaySales { EventId = payload.EventId, Day = day, Sold = total, Revenue = money });
                    await db.SaveChangesAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return;
            }
            catch (Exception e) when (attempt < 4 && ReportingDb.IsDuplicate(e))
            {
                // Another message for the same event created the row first. Count again.
            }
        }
    }
}

internal sealed class OrderConfirmedCounter(ReportingDb db, IConfiguration configuration) : SalesCounter(db, configuration)
{
    public override string Type => "OrderConfirmed";

    protected override int Sign => 1;
}

/// <summary>A cancelled order is not counted in sold tickets or revenue (F12).</summary>
internal sealed class OrderCancelledCounter(ReportingDb db, IConfiguration configuration) : SalesCounter(db, configuration)
{
    public override string Type => "OrderCancelled";

    protected override int Sign => -1;
}

internal sealed record SalesQuery(Guid OrganizerId, Guid EventId) : IRequest<Result<SalesResponse>>;

internal sealed record SalesResponse(
    Guid EventId, string Title, string Currency, int TicketsSold, decimal Revenue, DateTimeOffset AsOf,
    IReadOnlyList<CategorySalesResponse> Categories, IReadOnlyList<DaySalesResponse> Days);

internal sealed record CategorySalesResponse(Guid CategoryId, string Name, int Sold, decimal Revenue);

internal sealed record DaySalesResponse(DateOnly Date, int Sold, decimal Revenue);

/// <summary>Reads only the totals, never the booking tables, so opening it cannot slow sales.</summary>
internal sealed class SalesHandler(ReportingDb db, ICatalogEvents catalog, IConfiguration configuration, TimeProvider time)
    : IRequestHandler<SalesQuery, Result<SalesResponse>>
{
    public async Task<Result<SalesResponse>> Handle(SalesQuery query, CancellationToken cancellationToken)
    {
        if (!await catalog.IsOrganizerAsync(query.EventId, query.OrganizerId, cancellationToken)
            || await catalog.GetAsync(query.EventId, cancellationToken) is not { } brief)
        {
            return Error.NotFound("Event not found");
        }

        var categories = await db.CategorySales.AsNoTracking().Where(c => c.EventId == query.EventId).ToListAsync(cancellationToken);
        var days = await db.DaySales.AsNoTracking().Where(d => d.EventId == query.EventId).OrderBy(d => d.Day).ToListAsync(cancellationToken);

        return new SalesResponse(
            brief.EventId, brief.Title, configuration["Reporting:Currency"] ?? "EGP",
            categories.Sum(c => c.Sold), categories.Sum(c => c.Revenue), time.GetUtcNow(),
            brief.Categories.Select(c =>
            {
                var row = categories.FirstOrDefault(x => x.CategoryId == c.CategoryId);
                return new CategorySalesResponse(c.CategoryId, c.Name, row?.Sold ?? 0, row?.Revenue ?? 0);
            }).ToList(),
            days.Select(d => new DaySalesResponse(d.Day, d.Sold, d.Revenue)).ToList());
    }
}

internal static class Reporting
{
    public static TimeZoneInfo Zone(IConfiguration configuration)
    {
        var id = configuration["Reporting:TimeZone"] ?? "Africa/Cairo";
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
        }
    }
}

/// <summary>The only public entry point of the Reporting module.</summary>
public static class ReportingModule
{
    public static IServiceCollection AddReportingModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TixHub")
            ?? throw new InvalidOperationException("Connection string 'TixHub' is missing.");
        services.AddDbContext<ReportingDb>(options => options.UseSqlServer(connectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReportingDb.Schema)));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IMessageHandler, OrderConfirmedCounter>();
        services.AddScoped<IMessageHandler, OrderCancelledCounter>();
        return services;
    }

    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/my/events/{eventId:guid}/sales", async (
            Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new SalesQuery(Guid.Parse(user.FindFirstValue(TokenClaims.UserId)!), eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        }).WithTags("Reporting").RequireAuthorization(p => p.RequireRole(Roles.Organizer));
        return app;
    }

    public static async Task InitializeReportingAsync(this IApplicationBuilder app)
    {
        await using var scope = app.ApplicationServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ReportingDb>().Database.MigrateAsync();
    }
}
