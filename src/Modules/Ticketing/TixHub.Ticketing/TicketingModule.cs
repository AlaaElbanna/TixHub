using System.Security.Claims;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using TixHub.BuildingBlocks.Messaging;
using TixHub.Identity.Contracts;
using TixHub.Ticketing.CheckIn;
using TixHub.Ticketing.Checkouts;
using TixHub.Ticketing.Jobs;
using TixHub.Ticketing.Orders;
using TixHub.Ticketing.Refunds;
using TixHub.Ticketing.Waitlist;
using TixHub.Ticketing.Reservations;

namespace TixHub.Ticketing;

internal sealed record ReserveRequest(IReadOnlyList<Guid> SeatIds);

internal sealed record ScanRequest(string? Code, string? Gate);

internal sealed record JoinRequest(int Seats, bool AcceptFewer = false);

internal sealed class SeatAvailability(TicketingDb db, TimeProvider time) : ISeatAvailability
{
    public async Task<IReadOnlyCollection<Guid>> TakenSeatsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await db.SeatClaims.AsNoTracking()
            .Where(c => c.EventId == eventId && (c.ExpiresAt == null || c.ExpiresAt > now))
            .Select(c => c.SeatId)
            .ToListAsync(cancellationToken);
    }
}

/// <summary>Records that an order was confirmed. Emails and reports will listen here (M3).</summary>
internal sealed class OrderConfirmedLog(ILogger<OrderConfirmedLog> logger) : IMessageHandler
{
    public string Type => "OrderConfirmed";

    public Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        logger.LogInformation("Order confirmed: {Payload}", message.Payload);
        return Task.CompletedTask;
    }
}

/// <summary>The only public entry point of the Ticketing module.</summary>
public static class TicketingModule
{
    public static IServiceCollection AddTicketingModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TixHub")
            ?? throw new InvalidOperationException("Connection string 'TixHub' is missing.");

        services.AddDbContext<TicketingDb>(options => options.UseSqlServer(connectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", TicketingDb.Schema)));
        services.TryAddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(typeof(TicketingModule).Assembly, includeInternalTypes: true);
        services.AddScoped<CheckoutOrchestrator>();
        services.AddScoped<TicketingJobs>();
        services.AddScoped<TixHub.Ticketing.Refunds.RefundService>();
        services.AddScoped<TixHub.Ticketing.Waitlist.WaitlistService>();
        services.AddScoped<TixHub.Ticketing.Refunds.EventCancellationProcessor>();
        services.AddScoped<IMessageHandler, TixHub.Ticketing.Refunds.EventCancelledHandler>();
        services.AddScoped<ISeatAvailability, SeatAvailability>();
        services.AddScoped<TixHub.Ticketing.Contracts.ITicketingQueries, TicketingQueries>();
        services.AddScoped<IMessageHandler, OrderConfirmedLog>();

        return services;
    }

    public static IEndpointRouteBuilder MapTicketingEndpoints(this IEndpointRouteBuilder app)
    {
        var customer = app.MapGroup("/api").WithTags("Ticketing")
            .RequireAuthorization(p => p.RequireRole(Roles.Customer));

        customer.MapPost("/events/{eventId:guid}/reservations", async (
            Guid eventId, ReserveRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ReserveSeatsCommand(UserId(user), eventId, request.SeatIds), ct);
            return result.IsSuccess
                ? Results.Created($"/api/orders/{result.Value.OrderId}", result.Value)
                : result.ToProblem();
        });

        customer.MapDelete("/reservations/{orderId:guid}", async (
            Guid orderId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ReleaseReservationCommand(UserId(user), orderId), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        });

        customer.MapPost("/orders/{orderId:guid}/payment", async (
            Guid orderId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new PayOrderCommand(UserId(user), orderId), ct);
            if (!result.IsSuccess)
            {
                return result.ToProblem();
            }

            // 202: the gateway has not answered yet; the job continues (NFR-7).
            return result.Value.Status is "Charging" or "Paid" or "Refunding"
                ? Results.Accepted($"/api/orders/{orderId}", result.Value)
                : Results.Ok(result.Value);
        });

        customer.MapPost("/orders/{orderId:guid}/cancellation", async (
            Guid orderId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new CancelOrderCommand(UserId(user), orderId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        });

        customer.MapPost("/events/{eventId:guid}/waitlist", async (
            Guid eventId, JoinRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new JoinWaitlistCommand(UserId(user), eventId, request.Seats, request.AcceptFewer), ct);
            return result.IsSuccess ? Results.Created($"/api/events/{eventId}/waitlist", result.Value) : result.ToProblem();
        });

        customer.MapGet("/events/{eventId:guid}/waitlist", async (
            Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetWaitlistQuery(UserId(user), eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        });

        customer.MapDelete("/events/{eventId:guid}/waitlist", async (
            Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new LeaveWaitlistCommand(UserId(user), eventId), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        });

        customer.MapGet("/orders", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListOrdersQuery(UserId(user)), ct);
            return result.IsSuccess ? Results.Ok(new { orders = result.Value }) : result.ToProblem();
        });

        customer.MapGet("/orders/{orderId:guid}", async (
            Guid orderId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetOrderQuery(UserId(user), orderId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        });

        customer.MapGet("/orders/{orderId:guid}/tickets.pdf", async (
            Guid orderId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetOrderPdfQuery(UserId(user), orderId), ct);
            return result.IsSuccess ? Results.File(result.Value, "application/pdf", "tickets.pdf") : result.ToProblem();
        });

        customer.MapGet("/tickets", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ListTicketsQuery(UserId(user)), ct);
            return result.IsSuccess ? Results.Ok(new { tickets = result.Value }) : result.ToProblem();
        });

        customer.MapGet("/tickets/{ticketId:guid}/qr", async (
            Guid ticketId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetTicketQrQuery(UserId(user), ticketId), ct);
            return result.IsSuccess ? Results.File(result.Value, "image/png") : result.ToProblem();
        });

        var organizerEvents = app.MapGroup("/api/my/events/{eventId:guid}").WithTags("Ticketing")
            .RequireAuthorization(p => p.RequireRole(Roles.Organizer));
        var organizer = organizerEvents.MapGroup("/cancellation");

        organizer.MapGet("", async (Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new CancellationProgressQuery(UserId(user), eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        });

        organizer.MapPost("/retry", async (Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new RetryRefundsCommand(UserId(user), eventId), ct);
            return result.IsSuccess ? Results.Ok(new { retried = result.Value }) : result.ToProblem();
        });

        organizerEvents.MapGet("/attendance", async (Guid eventId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new AttendanceQuery(UserId(user), eventId), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        });

        var gate = app.MapGroup("/api/events/{eventId:guid}/check-ins").WithTags("Ticketing")
            .RequireAuthorization(p => p.RequireRole(Roles.GateStaff));

        gate.MapPost("", async (Guid eventId, ScanRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new ScanTicketCommand(UserId(user), eventId, request.Code ?? "", request.Gate ?? ""), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        });

        return app;
    }

    /// <summary>Applies migrations and registers the recurring jobs.</summary>
    public static async Task InitializeTicketingAsync(this IApplicationBuilder app)
    {
        await using var scope = app.ApplicationServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TicketingDb>().Database.MigrateAsync();

        if (scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue("Jobs:Enabled", true))
        {
            var jobs = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
            jobs.AddOrUpdate<TicketingJobs>("ticketing-expire",
                j => j.ExpireReservationsAsync(CancellationToken.None), Cron.Minutely());
            jobs.AddOrUpdate<TicketingJobs>("ticketing-checkouts",
                j => j.ContinueCheckoutsAsync(CancellationToken.None), Cron.Minutely());
            // Every 10 seconds, so a confirmation is not a minute late.
            jobs.AddOrUpdate<TicketingJobs>("ticketing-event-cancellations",
                j => j.ProcessEventCancellationsAsync(CancellationToken.None), "*/10 * * * * *");
            jobs.AddOrUpdate<TicketingJobs>("ticketing-waitlists",
                j => j.ProcessWaitlistsAsync(CancellationToken.None), "*/10 * * * * *");
            jobs.AddOrUpdate<TicketingJobs>("ticketing-refunds",
                j => j.ContinueRefundsAsync(CancellationToken.None), Cron.Minutely());
            jobs.AddOrUpdate<TicketingJobs>("ticketing-outbox",
                j => j.SendMessagesAsync(CancellationToken.None), "*/10 * * * * *");
        }
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(TokenClaims.UserId)!);
}
