using System.Collections.Concurrent;
using TixHub.Notifications;

namespace TixHub.IntegrationTests;

/// <summary>Stands for the messaging provider. A test scripts what it answers for one recipient and reads what it sent.</summary>
internal sealed class FakeProvider : IMessageProvider
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<SendOutcome>> _scripts = new();
    private readonly ConcurrentDictionary<string, bool> _sendDespiteUnknown = new();

    public ConcurrentQueue<(Guid Id, string Email)> Sent { get; } = new();

    /// <summary>The next answers for this recipient, in order. After that, every message is sent.</summary>
    public void Script(string email, params SendOutcome[] outcomes)
    {
        var queue = _scripts.GetOrAdd(email, _ => new ConcurrentQueue<SendOutcome>());
        foreach (var outcome in outcomes)
        {
            queue.Enqueue(outcome);
        }
    }

    /// <summary>Whether a message with an unclear answer was sent all the same.</summary>
    public void SendDespiteUnknown(string email, bool sent) => _sendDespiteUnknown[email] = sent;

    public Task<SendOutcome> SendEmailAsync(Notification notification, CancellationToken cancellationToken)
    {
        var outcome = _scripts.TryGetValue(notification.Email, out var queue) && queue.TryDequeue(out var next)
            ? next
            : SendOutcome.Sent;
        if (outcome == SendOutcome.Sent
            || (outcome == SendOutcome.Unknown && _sendDespiteUnknown.GetValueOrDefault(notification.Email)))
        {
            Sent.Enqueue((notification.Id, notification.Email));
        }

        return Task.FromResult(outcome);
    }

    public Task<bool> WasSentAsync(Notification notification, CancellationToken cancellationToken) =>
        Task.FromResult(Sent.Any(s => s.Id == notification.Id));

    public int SentTo(string email) => Sent.Count(s => s.Email == email);
}
