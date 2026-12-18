using System.Net;
using System.Net.Http.Json;

namespace TixHub.Notifications;

internal enum SendOutcome
{
    Sent,
    /// <summary>The provider said it did not send. Sending again is safe.</summary>
    NotSent,
    /// <summary>No clear answer. The message may or may not have gone.</summary>
    Unknown,
}

internal interface IMessageProvider
{
    Task<SendOutcome> SendEmailAsync(Notification notification, CancellationToken cancellationToken);

    /// <summary>Asks the provider's list of sent messages whether this notification went out.</summary>
    Task<bool> WasSentAsync(Notification notification, CancellationToken cancellationToken);
}

internal sealed class HttpMessageProvider(HttpClient http) : IMessageProvider
{
    private sealed record Sent(string? Reference);

    public async Task<SendOutcome> SendEmailAsync(Notification notification, CancellationToken cancellationToken)
    {
        try
        {
            // The reference is not shown to the customer. The provider stores it with the message.
            var response = await http.PostAsJsonAsync("emails", new
            {
                to = notification.Email,
                subject = notification.Subject,
                body = notification.Body,
                reference = notification.Id.ToString(),
            }, cancellationToken);
            return response.StatusCode switch
            {
                HttpStatusCode.OK => SendOutcome.Sent,
                HttpStatusCode.ServiceUnavailable => SendOutcome.NotSent,
                _ => SendOutcome.Unknown,
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return SendOutcome.Unknown;
        }
    }

    public async Task<bool> WasSentAsync(Notification notification, CancellationToken cancellationToken)
    {
        var sent = await http.GetFromJsonAsync<List<Sent>>(
            $"messages?recipient={Uri.EscapeDataString(notification.Email)}&reference={notification.Id}", cancellationToken);
        return sent is { Count: > 0 };
    }
}
