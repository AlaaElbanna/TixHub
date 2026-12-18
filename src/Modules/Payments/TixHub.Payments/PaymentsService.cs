using Microsoft.EntityFrameworkCore;
using TixHub.Payments.Contracts;

namespace TixHub.Payments;

internal sealed class PaymentsService(PaymentsDb db, IPaymentGateway gateway, TimeProvider time) : IPayments
{
    public Task<PaymentResult> ChargeAsync(
        Guid requestId, Guid orderId, Guid customerId, decimal amount, string currency,
        CancellationToken cancellationToken) =>
        SendAsync(new Payment
        {
            RequestId = requestId,
            Kind = PaymentKind.Charge,
            OrderId = orderId,
            CustomerId = customerId,
            Amount = amount,
            Currency = currency,
        }, cancellationToken);

    public async Task<PaymentResult> RefundAsync(
        Guid requestId, Guid chargeRequestId, decimal amount, CancellationToken cancellationToken)
    {
        var charge = await db.Payments.AsNoTracking()
            .SingleAsync(p => p.RequestId == chargeRequestId, cancellationToken);
        return await SendAsync(new Payment
        {
            RequestId = requestId,
            Kind = PaymentKind.Refund,
            OrderId = charge.OrderId,
            CustomerId = charge.CustomerId,
            ChargeRequestId = chargeRequestId,
            Amount = amount,
            Currency = charge.Currency,
        }, cancellationToken);
    }

    private async Task<PaymentResult> SendAsync(Payment wanted, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.RequestId == wanted.RequestId, cancellationToken);
        if (payment is null)
        {
            wanted.CreatedAt = time.GetUtcNow();
            db.Payments.Add(wanted);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                payment = wanted;
            }
            catch (DbUpdateException)
            {
                // Recorded by a concurrent call with the same request id.
                db.ChangeTracker.Clear();
                payment = await db.Payments.SingleAsync(p => p.RequestId == wanted.RequestId, cancellationToken);
            }
        }

        if (payment.Status != PaymentStatus.Pending)
        {
            return new PaymentResult(payment.Status, payment.Reason);
        }

        // Once money may move, the answer is recorded even if the caller has gone away.
        var result = await gateway.SendAsync(payment, CancellationToken.None);
        if (result.Status != PaymentStatus.Pending)
        {
            payment.Status = result.Status;
            payment.Reason = result.Reason;
            await db.SaveChangesAsync(CancellationToken.None);
        }

        return result;
    }
}
