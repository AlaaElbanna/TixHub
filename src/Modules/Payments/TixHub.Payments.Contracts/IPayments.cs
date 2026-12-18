namespace TixHub.Payments.Contracts;

/// <summary>
/// Money movements. Every call is identified by a request id: repeating it returns the same
/// result and moves no money twice.
/// </summary>
public interface IPayments
{
    Task<PaymentResult> ChargeAsync(
        Guid requestId, Guid orderId, Guid customerId, decimal amount, string currency,
        CancellationToken cancellationToken);

    Task<PaymentResult> RefundAsync(
        Guid requestId, Guid chargeRequestId, decimal amount, CancellationToken cancellationToken);
}

/// <summary>Pending means the gateway has not answered: ask again with the same request id.</summary>
public enum PaymentStatus
{
    Pending,
    Succeeded,
    Failed,
}

public sealed record PaymentResult(PaymentStatus Status, string? Reason = null);
