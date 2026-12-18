namespace TixHub.Notifications;

internal enum NotificationStatus
{
    Pending,
    /// <summary>The provider was called. If the answer is unknown, the provider's list decides.</summary>
    Sending,
    Sent,
    /// <summary>Not needed: another email already told the customer.</summary>
    Skipped,
}

internal sealed class Notification
{
    public Guid Id { get; set; }

    /// <summary>
    /// What this notification is about, e.g. "OrderConfirmed:{orderId}". Unique, so the same
    /// occurrence arriving twice makes one notification (SRS F11).
    /// </summary>
    public string Dedup { get; set; } = "";

    public Guid RecipientId { get; set; }
    public string Email { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public NotificationStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? TraceId { get; set; }
}
