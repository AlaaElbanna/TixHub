using Hangfire;
using TixHub.BuildingBlocks.Diagnostics;
using TixHub.BuildingBlocks.Messaging;

namespace TixHub.Catalog.Outbox;

/// <summary>A message saved with the change that caused it, and sent afterwards.</summary>
internal sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? TraceId { get; set; }

    public static OutboxMessage Create(string type, object payload, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        Type = type,
        Payload = System.Text.Json.JsonSerializer.Serialize(payload),
        OccurredAt = now,
        TraceId = Tracing.CurrentTraceId,
    };
}

internal sealed class OutboxJob(CatalogDb db, IMessageTransport transport, TimeProvider time)
{
    public const string Id = "catalog-outbox";

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Outbox.Where(m => m.SentAt == null).OrderBy(m => m.OccurredAt)
            .Take(200).ToListAsync(cancellationToken);
        foreach (var message in pending)
        {
            try
            {
                await transport.PublishAsync(new Message(message.Id, message.Type, message.Payload, message.TraceId), cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Stays unsent and is tried again; the messages behind it are not held up.
                continue;
            }

            message.SentAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
