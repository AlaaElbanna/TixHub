using System.Collections.Concurrent;

// The payment gateway of SRS section 2.1: slow, failing, sometimes silent, and safe to repeat.
// Records are kept in memory.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var records = new ConcurrentDictionary<Guid, Record>();
var failureRate = builder.Configuration.GetValue("FailureRate", 0.20);
var timeoutRate = builder.Configuration.GetValue("TimeoutRate", 0.05);

async Task<IResult> Handle(string kind, Guid requestId, decimal amount, Guid? chargeRequestId)
{
    // The outcome is decided and recorded once; a repeated request returns it and moves no money again.
    var record = records.GetOrAdd(requestId, id =>
    {
        var roll = Random.Shared.NextDouble();
        var status = roll >= failureRate ? "succeeded" : roll < failureRate / 2 ? "declined" : "error";
        return new Record(id, kind, amount, chargeRequestId, status, DateTimeOffset.UtcNow);
    });

    // A silent call: the money has moved (or not), and the caller does not learn which.
    var delay = Random.Shared.NextDouble() < timeoutRate
        ? TimeSpan.FromSeconds(35)
        : TimeSpan.FromMilliseconds(Random.Shared.Next(200, 5001));
    await Task.Delay(delay);

    return record.Status switch
    {
        "succeeded" => Results.Ok(new { status = record.Status }),
        "declined" => Results.Json(new { status = record.Status, reason = "The payment was declined." }, statusCode: 402),
        _ => Results.Json(new { status = record.Status, reason = "The gateway had a technical error." }, statusCode: 500),
    };
}

app.MapPost("/charges", (Charge charge) => Handle("charge", charge.RequestId, charge.Amount, null));
app.MapPost("/refunds", (Refund refund) => Handle("refund", refund.RequestId, refund.Amount, refund.ChargeRequestId));
app.MapGet("/records", () => records.Values.OrderBy(r => r.At));
app.MapGet("/health", () => "Healthy");

app.Run();

internal sealed record Charge(Guid RequestId, Guid CustomerId, decimal Amount, string Currency);
internal sealed record Refund(Guid RequestId, Guid ChargeRequestId, decimal Amount);
internal sealed record Record(Guid RequestId, string Kind, decimal Amount, Guid? ChargeRequestId, string Status, DateTimeOffset At);
