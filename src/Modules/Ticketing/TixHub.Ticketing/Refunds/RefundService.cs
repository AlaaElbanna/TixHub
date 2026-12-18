using Microsoft.Extensions.Logging;

namespace TixHub.Ticketing.Refunds;

/// <summary>
/// Sends a saved refund to the gateway and records the answer. Safe to call again at any time:
/// a refund that is done is left alone, and one the gateway did not answer is asked again with the same request id.
/// </summary>
internal sealed class RefundService(TicketingDb db, IPayments payments, TimeProvider time, ILogger<RefundService> logger)
{
    public async Task<Refund> AdvanceAsync(Guid refundId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var refund = await db.Refunds.SingleAsync(r => r.Id == refundId, cancellationToken);
        if (refund.Status != RefundStatus.Pending)
        {
            return refund;
        }

        var result = await payments.RefundAsync(refund.RequestId, refund.ChargeRequestId, refund.Amount, cancellationToken);
        refund.UpdatedAt = time.GetUtcNow();
        switch (result.Status)
        {
            case PaymentStatus.Succeeded:
                refund.Status = RefundStatus.Succeeded;
                refund.LastError = null;
                break;
            case PaymentStatus.Failed:
                // A clear refusal: nothing moved, so the next try is a new request.
                refund.Attempts++;
                refund.LastError = result.Reason;
                refund.RequestId = Guid.CreateVersion7();
                if (refund.Attempts >= Refund.MaxAttempts)
                {
                    refund.Status = RefundStatus.Failed;
                }

                break;
            default:
                // No answer. The money may have moved, so the same request id is asked again.
                break;
        }

        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception e) when (TicketingDb.IsConflict(e))
        {
            logger.LogInformation("Refund {RefundId} was moved by someone else.", refundId);
        }

        db.ChangeTracker.Clear();
        return await db.Refunds.AsNoTracking().SingleAsync(r => r.Id == refundId, cancellationToken);
    }
}
