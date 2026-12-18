using Microsoft.EntityFrameworkCore;
using TixHub.Payments.Contracts;

namespace TixHub.Payments;

internal enum PaymentKind
{
    Charge,
    Refund,
}

/// <summary>One money movement. Written before the gateway is called, so a crash cannot lose it.</summary>
internal sealed class Payment
{
    public Guid RequestId { get; set; }
    public PaymentKind Kind { get; set; }
    public Guid OrderId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid? ChargeRequestId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public PaymentStatus Status { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class PaymentsDb(DbContextOptions<PaymentsDb> options) : DbContext(options)
{
    public const string Schema = "payments";

    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);
        model.Entity<Payment>(payment =>
        {
            payment.HasKey(p => p.RequestId);
            payment.Property(p => p.RequestId).ValueGeneratedNever();
            payment.Property(p => p.Kind).HasConversion<string>().HasMaxLength(10);
            payment.Property(p => p.Status).HasConversion<string>().HasMaxLength(10);
            payment.Property(p => p.Amount).HasPrecision(18, 2);
            payment.Property(p => p.Currency).HasMaxLength(3);
            payment.Property(p => p.Reason).HasMaxLength(200);
            payment.HasIndex(p => p.OrderId);
        });
    }
}
