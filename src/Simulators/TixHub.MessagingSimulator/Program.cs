using System.Collections.Concurrent;

// The messaging provider of SRS section 2.2: 100 ms to 3 s per call, 10% of calls fail.
// A failed call sends nothing. Every message actually sent is recorded and can be listed.
// "LostResponseRate" (default 0) makes some calls send the message and then fail, the case
// where the caller cannot know what happened. Records are kept in memory.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var sent = new ConcurrentQueue<Sent>();
var failureRate = builder.Configuration.GetValue("FailureRate", 0.10);
var lostResponseRate = builder.Configuration.GetValue("LostResponseRate", 0.0);

async Task<IResult> Send(HttpContext http, ILogger<Program> logger, string channel, string recipient, string? subject,
    string body, string? reference, Attachment? attachment)
{
    await Task.Delay(Random.Shared.Next(100, 3001));
    var roll = Random.Shared.NextDouble();
    if (roll < failureRate)
    {
        return Results.Json(new { error = "The provider could not send the message." }, statusCode: 503);
    }

    sent.Enqueue(new Sent(Guid.NewGuid(), channel, recipient, subject, body, reference, attachment?.FileName, DateTimeOffset.UtcNow));
    logger.LogInformation("Sent {Channel} to {Recipient} reference {Reference} traceparent {Trace}",
        channel, recipient, reference, http.Request.Headers.TraceParent.ToString());

    return roll < failureRate + lostResponseRate
        ? Results.Json(new { error = "The provider lost its answer." }, statusCode: 504)
        : Results.Ok(new { status = "sent" });
}

app.MapPost("/emails", (HttpContext http, ILogger<Program> logger, Email m) =>
    Send(http, logger, "email", m.To, m.Subject, m.Body, m.Reference, m.Attachment));
app.MapPost("/sms", (HttpContext http, ILogger<Program> logger, Sms m) =>
    Send(http, logger, "sms", m.To, null, m.Body, m.Reference, null));
app.MapGet("/messages", (string? recipient, string? reference) => sent
    .Where(s => (recipient is null || s.Recipient == recipient) && (reference is null || s.Reference == reference))
    .OrderBy(s => s.At));
app.MapGet("/health", () => "Healthy");

app.Run();

internal sealed record Attachment(string FileName, string ContentBase64);
internal sealed record Email(string To, string Subject, string Body, string? Reference, Attachment? Attachment);
internal sealed record Sms(string To, string Body, string? Reference);
internal sealed record Sent(Guid Id, string Channel, string Recipient, string? Subject, string Body, string? Reference, string? Attachment, DateTimeOffset At);
