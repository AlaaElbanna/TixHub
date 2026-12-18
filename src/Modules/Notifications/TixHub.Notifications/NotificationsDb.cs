using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace TixHub.Notifications;

internal sealed class NotificationsDb(DbContextOptions<NotificationsDb> options) : DbContext(options)
{
    public const string Schema = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();

    public static bool IsDuplicate(Exception e) =>
        (e as SqlException ?? e.InnerException as SqlException)?.Number is 2601 or 2627;

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);
        model.Entity<Notification>(n =>
        {
            n.Property(x => x.Id).ValueGeneratedNever();
            n.Property(x => x.Dedup).HasMaxLength(200);
            n.HasIndex(x => x.Dedup).IsUnique();
            n.Property(x => x.Email).HasMaxLength(256);
            n.Property(x => x.Subject).HasMaxLength(200);
            n.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            n.HasIndex(x => new { x.Status, x.NextAttemptAt });
        });
    }
}
