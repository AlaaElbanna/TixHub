namespace TixHub.Catalog.Data;

internal sealed class CatalogDb(DbContextOptions<CatalogDb> options) : DbContext(options)
{
    public const string Schema = "catalog";
    private const string RowVersion = "RowVersion";

    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<Seat> Seats => Set<Seat>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<GateAssignment> GateAssignments => Set<GateAssignment>();
    public DbSet<Outbox.OutboxMessage> Outbox => Set<Outbox.OutboxMessage>();

    /// <summary>Saves, and reports false when someone else changed the same data first.</summary>
    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);
        model.Entity<Outbox.OutboxMessage>(m =>
        {
            m.ToTable("Outbox");
            m.Property(x => x.Id).ValueGeneratedNever();
            m.Property(x => x.Type).HasMaxLength(100);
            m.HasIndex(x => x.SentAt);
        });

        model.Entity<Venue>(venue =>
        {
            venue.Property(v => v.Id).ValueGeneratedNever();
            venue.Property(v => v.Name).HasMaxLength(150);
            venue.Property(v => v.Address).HasMaxLength(300);
            venue.Property(v => v.City).HasMaxLength(100);
            venue.Property<byte[]>(RowVersion).IsRowVersion();
            venue.HasIndex(v => v.OrganizerId);
            venue.HasIndex(v => v.City);
            venue.HasMany(v => v.Seats).WithOne().HasForeignKey(s => s.VenueId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Seat>(seat =>
        {
            seat.Property(s => s.Id).ValueGeneratedNever();
            seat.Property(s => s.Section).HasMaxLength(50);
            seat.Property(s => s.Row).HasMaxLength(50);
            seat.HasIndex(s => new { s.VenueId, s.Section, s.Row, s.Number }).IsUnique();
        });

        model.Entity<Event>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Category).HasMaxLength(50);
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
            e.Property<byte[]>(RowVersion).IsRowVersion();
            e.HasOne<Venue>().WithMany().HasForeignKey(x => x.VenueId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.OrganizerId);
            e.HasIndex(x => new { x.State, x.StartsAt });
            e.HasIndex(x => new { x.Category, x.StartsAt });
            e.HasMany(x => x.Categories).WithOne().HasForeignKey(c => c.EventId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<TicketCategory>(category =>
        {
            category.ToTable("TicketCategories");
            category.Property(c => c.Id).ValueGeneratedNever();
            category.Property(c => c.Name).HasMaxLength(50);
            category.Property(c => c.Price).HasPrecision(18, 2);
            category.Property(c => c.EarlyBirdPrice).HasPrecision(18, 2);
            category.OwnsMany(c => c.Rows, rows =>
            {
                rows.ToTable("CategoryRows");
                rows.WithOwner().HasForeignKey("CategoryId");
                rows.Property(r => r.Section).HasMaxLength(50);
                rows.Property(r => r.Row).HasMaxLength(50);
                rows.HasKey("CategoryId", nameof(CategoryRow.Section), nameof(CategoryRow.Row));
                rows.Ignore(r => r.Key);
            });
        });

        model.Entity<GateAssignment>(assignment =>
        {
            assignment.HasKey(a => new { a.EventId, a.UserId });
            assignment.HasOne<Event>().WithMany().HasForeignKey(a => a.EventId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
