using Microsoft.Data.SqlClient;

namespace TixHub.Ticketing.Data;

internal sealed class TicketingDb(DbContextOptions<TicketingDb> options) : DbContext(options)
{
    public const string Schema = "ticketing";

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<SeatClaim> SeatClaims => Set<SeatClaim>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketScan> TicketScans => Set<TicketScan>();
    public DbSet<Checkout> Checkouts => Set<Checkout>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();
    public DbSet<EventCancellation> EventCancellations => Set<EventCancellation>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    /// <summary>A lost race: a duplicate key, a deadlock, or a row changed by someone else.</summary>
    public static bool IsConflict(Exception e) =>
        e is DbUpdateConcurrencyException
        || (e as SqlException ?? e.InnerException as SqlException)?.Number is 2601 or 2627 or 1205;

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);

        model.Entity<Order>(order =>
        {
            order.Property(o => o.Id).ValueGeneratedNever();
            order.Property(o => o.EventTitle).HasMaxLength(200);
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.Total).HasPrecision(18, 2);
            order.Property(o => o.Currency).HasMaxLength(3);
            order.Property<byte[]>("RowVersion").IsRowVersion();
            order.HasIndex(o => new { o.CustomerId, o.CreatedAt });
            order.HasIndex(o => new { o.Status, o.ExpiresAt });
            order.OwnsMany(o => o.Seats, seats =>
            {
                seats.ToTable("OrderSeats");
                seats.WithOwner().HasForeignKey("OrderId");
                seats.HasKey("OrderId", nameof(OrderSeat.SeatId));
                seats.Property(s => s.SeatId).ValueGeneratedNever();
                seats.Property(s => s.Label).HasMaxLength(120);
                seats.Property(s => s.Price).HasPrecision(18, 2);
            });
        });

        model.Entity<SeatClaim>(claim =>
        {
            claim.HasKey(c => new { c.EventId, c.SeatId });
            claim.HasIndex(c => new { c.EventId, c.CustomerId, c.Slot }).IsUnique();
            claim.HasIndex(c => c.OrderId);
            claim.ToTable(t => t.HasCheckConstraint("CK_SeatClaims_Slot", $"[Slot] BETWEEN 1 AND {Limits.SeatsPerCustomer}"));
        });

        model.Entity<Ticket>(ticket =>
        {
            ticket.Property(t => t.Id).ValueGeneratedNever();
            ticket.Property(t => t.EventTitle).HasMaxLength(200);
            ticket.Property(t => t.SeatLabel).HasMaxLength(120);
            ticket.Property(t => t.Code).HasMaxLength(32);
            ticket.HasIndex(t => t.Code).IsUnique();
            ticket.HasIndex(t => new { t.OrderId, t.SeatId }).IsUnique();
            ticket.HasIndex(t => t.CustomerId);
            ticket.Property(t => t.AdmittedGate).HasMaxLength(60);
            // Attendance counts the admitted tickets of one event.
            ticket.HasIndex(t => new { t.EventId, t.AdmittedAt });
        });

        model.Entity<TicketScan>(scan =>
        {
            scan.Property(s => s.Id).ValueGeneratedNever();
            scan.Property(s => s.Code).HasMaxLength(64);
            scan.Property(s => s.Gate).HasMaxLength(60);
            scan.Property(s => s.Result).HasConversion<string>().HasMaxLength(20);
            scan.Property(s => s.Reason).HasMaxLength(40);
            scan.HasIndex(s => new { s.EventId, s.ScannedAt });
        });

        model.Entity<Checkout>(checkout =>
        {
            checkout.Property(c => c.Id).ValueGeneratedNever();
            checkout.Property(c => c.Step).HasConversion<string>().HasMaxLength(20);
            checkout.Property(c => c.Reason).HasMaxLength(300);
            checkout.Property<byte[]>("RowVersion").IsRowVersion();
            // One payment at a time for an order, and never a second one after success.
            checkout.HasIndex(c => c.OrderId).IsUnique().HasFilter("[Step] <> 'Failed'");
            checkout.HasIndex(c => c.Step);
        });

        model.Entity<WaitlistEntry>(w =>
        {
            w.Property(x => x.Id).ValueGeneratedNever();
            w.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            w.Property<byte[]>("RowVersion").IsRowVersion();
            // A customer is on the waitlist of an event once at a time.
            w.HasIndex(x => new { x.EventId, x.CustomerId }).IsUnique().HasFilter("[Status] IN ('Waiting', 'Offered')");
            w.HasIndex(x => new { x.EventId, x.Status, x.JoinedAt });
            w.HasIndex(x => x.OfferOrderId);
        });

        model.Entity<EventCancellation>(c =>
        {
            c.HasKey(x => x.EventId);
            c.Property(x => x.EventId).ValueGeneratedNever();
            c.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });

        model.Entity<Refund>(refund =>
        {
            refund.Property(r => r.Id).ValueGeneratedNever();
            refund.Property(r => r.Amount).HasPrecision(18, 2);
            refund.Property(r => r.Reason).HasConversion<string>().HasMaxLength(20);
            refund.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            refund.Property(r => r.LastError).HasMaxLength(300);
            refund.Property<byte[]>("RowVersion").IsRowVersion();
            // One refund per order, ever.
            refund.HasIndex(r => r.OrderId).IsUnique();
            refund.HasIndex(r => new { r.EventId, r.Status });
            refund.HasIndex(r => new { r.Status, r.UpdatedAt });
        });

        model.Entity<OutboxMessage>(message =>
        {
            message.ToTable("Outbox");
            message.Property(m => m.Id).ValueGeneratedNever();
            message.Property(m => m.Type).HasMaxLength(100);
            message.HasIndex(m => m.SentAt);
        });
    }
}
