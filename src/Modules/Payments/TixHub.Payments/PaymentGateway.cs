using System.Net;
using System.Net.Http.Json;
using TixHub.Payments.Contracts;

namespace TixHub.Payments;

internal interface IPaymentGateway
{
    Task<PaymentResult> SendAsync(Payment payment, CancellationToken cancellationToken);
}

internal sealed class HttpPaymentGateway(HttpClient http) : IPaymentGateway
{
    private sealed record Answer(string? Status, string? Reason);

    public async Task<PaymentResult> SendAsync(Payment payment, CancellationToken cancellationToken)
    {
        try
        {
            var response = payment.Kind == PaymentKind.Charge
                ? await http.PostAsJsonAsync("charges", new
                {
                    requestId = payment.RequestId,
                    customerId = payment.CustomerId,
                    amount = payment.Amount,
                    currency = payment.Currency,
                }, cancellationToken)
                : await http.PostAsJsonAsync("refunds", new
                {
                    requestId = payment.RequestId,
                    chargeRequestId = payment.ChargeRequestId,
                    amount = payment.Amount,
                }, cancellationToken);

            // The gateway answers 200, 402 (declined) or 500 (technical error), all with a status.
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PaymentRequired or HttpStatusCode.InternalServerError)
            {
                var answer = await response.Content.ReadFromJsonAsync<Answer>(cancellationToken);
                return answer?.Status == "succeeded"
                    ? new PaymentResult(PaymentStatus.Succeeded)
                    : new PaymentResult(PaymentStatus.Failed, answer?.Reason ?? "The payment failed.");
            }

            return new PaymentResult(PaymentStatus.Pending);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // No answer. The money may have moved, so the result is unknown, not failed.
            return new PaymentResult(PaymentStatus.Pending);
        }
    }
}
