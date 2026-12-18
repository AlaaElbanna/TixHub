using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace TixHub.Reporting;

internal sealed class CategorySales
{
    public Guid EventId { get; set; }
    public Guid CategoryId { get; set; }
    public int Sold { get; set; }
    public decimal Revenue { get; set; }
}

internal sealed class DaySales
{
    public Guid EventId { get; set; }
    public DateOnly Day { get; set; }
    public int Sold { get; set; }
    public decimal Revenue { get; set; }
}

/// <summary>A message already counted. Makes a repeated message change nothing.</summary>
internal sealed class ProcessedMessage
{
    public Guid Id { get; set; }
}

internal sealed class ReportingDb(DbContextOptions<ReportingDb> options) : DbContext(options)
{
    public const string Schema = "reporting";

    public DbSet<CategorySales> CategorySales => Set<CategorySales>();
    public DbSet<DaySales> DaySales => Set<DaySales>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    public static bool IsDuplicate(Exception e) =>
        (e as SqlException ?? e.InnerException as SqlException)?.Number is 2601 or 2627 or 1205;

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);
        model.Entity<CategorySales>(c =>
        {
            c.HasKey(x => new { x.EventId, x.CategoryId });
            c.Property(x => x.Revenue).HasPrecision(18, 2);
        });
        model.Entity<DaySales>(d =>
        {
            d.HasKey(x => new { x.EventId, x.Day });
            d.Property(x => x.Revenue).HasPrecision(18, 2);
        });
        model.Entity<ProcessedMessage>(p =>
        {
            p.Property(x => x.Id).ValueGeneratedNever();
        });
    }
}
