using System.Collections.Concurrent;
using TixHub.Payments;
using TixHub.Payments.Contracts;

namespace TixHub.IntegrationTests;

/// <summary>Stands for the payment gateway, so a test chooses what it answers.</summary>
internal sealed class FakeGateway : IPaymentGateway
{
    /// <summary>The answer for the orders of one customer. Success when nothing is set.</summary>
    public ConcurrentDictionary<Guid, PaymentStatus> Answers { get; } = new();

    public ConcurrentQueue<(Guid RequestId, Guid CustomerId, string Kind, decimal Amount)> Calls { get; } = new();

    /// <summary>The next answers to refunds of one customer. After that, refunds succeed.</summary>
    public ConcurrentDictionary<Guid, ConcurrentQueue<PaymentStatus>> RefundScript { get; } = new();

    public void ScriptRefunds(Guid customerId, params PaymentStatus[] answers)
    {
        var queue = RefundScript.GetOrAdd(customerId, _ => new ConcurrentQueue<PaymentStatus>());
        foreach (var answer in answers)
        {
            queue.Enqueue(answer);
        }
    }

    public Task<PaymentResult> SendAsync(Payment payment, CancellationToken cancellationToken)
    {
        Calls.Enqueue((payment.RequestId, payment.CustomerId, payment.Kind.ToString(), payment.Amount));
        var status = payment.Kind == PaymentKind.Charge
            ? Answers.GetValueOrDefault(payment.CustomerId, PaymentStatus.Succeeded)
            : RefundScript.TryGetValue(payment.CustomerId, out var script) && script.TryDequeue(out var next) ? next : PaymentStatus.Succeeded;
        return Task.FromResult(new PaymentResult(status, status == PaymentStatus.Failed ? "Declined." : null));
    }
}
