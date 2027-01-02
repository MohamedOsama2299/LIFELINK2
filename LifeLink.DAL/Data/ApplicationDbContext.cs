using LifeLink.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.DAL.Data;

/// <summary>
/// The central EF Core database context for LifeLink.
/// Configures entity mappings, geolocation precision, and applies global query filters for soft deletes.
/// </summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    // ───── DbSets ─────
    public DbSet<User> Users => Set<User>();
    public DbSet<Hospital> Hospitals => Set<Hospital>();
    public DbSet<BloodInventory> BloodInventories => Set<BloodInventory>();
    public DbSet<BloodBatch> BloodBatches => Set<BloodBatch>();
    public DbSet<BloodRequest> BloodRequests => Set<BloodRequest>();
    public DbSet<BloodDonation> BloodDonations => Set<BloodDonation>();
    public DbSet<DonationRequest> DonationRequests => Set<DonationRequest>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<BloodExchangeTransaction> BloodExchangeTransactions => Set<BloodExchangeTransaction>();
    public DbSet<AppointmentSlot> AppointmentSlots => Set<AppointmentSlot>();
    public DbSet<AiConversation> AiConversations => Set<AiConversation>();
    public DbSet<AiMessage> AiMessages => Set<AiMessage>();
    public DbSet<SosAlert> SosAlerts => Set<SosAlert>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ───── Apply all Fluent API configurations from this assembly ─────
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        // ───── Global Query Filters for Soft Deletes ─────
        // Ensures queries automatically exclude soft-deleted records.
        // Use .IgnoreQueryFilters() when explicitly querying deleted/archived records.
        modelBuilder.Entity<User>().HasQueryFilter(u => !u.IsDeleted);
        modelBuilder.Entity<Hospital>().HasQueryFilter(h => !h.IsDeleted);
        modelBuilder.Entity<BloodInventory>().HasQueryFilter(bi => !bi.IsDeleted);
        modelBuilder.Entity<BloodBatch>().HasQueryFilter(bb => !bb.IsDeleted);
        modelBuilder.Entity<BloodRequest>().HasQueryFilter(br => !br.IsDeleted);
        modelBuilder.Entity<BloodDonation>().HasQueryFilter(bd => !bd.IsDeleted);
        modelBuilder.Entity<DonationRequest>().HasQueryFilter(dr => !dr.IsDeleted);
        modelBuilder.Entity<BloodExchangeTransaction>().HasQueryFilter(bet => !bet.IsDeleted);
        modelBuilder.Entity<AppointmentSlot>().HasQueryFilter(s => !s.IsDeleted);
        modelBuilder.Entity<Notification>().HasQueryFilter(n => !n.IsDeleted);
        modelBuilder.Entity<RefreshToken>().HasQueryFilter(rt => !rt.IsDeleted);
        modelBuilder.Entity<AiConversation>().HasQueryFilter(c => !c.IsDeleted);
        modelBuilder.Entity<AiMessage>().HasQueryFilter(m => !m.IsDeleted);
        modelBuilder.Entity<SosAlert>().HasQueryFilter(s => !s.IsDeleted);
        modelBuilder.Entity<Campaign>().HasQueryFilter(c => !c.IsDeleted);

        // ───── Geolocation Precision Configuration (Google Maps standard) ─────
        // Precision (9, 6) allows up to ±999.999999, providing ~10cm accuracy for coordinates.
        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(u => u.Latitude)
                  .HasPrecision(9, 6);

            entity.Property(u => u.Longitude)
                  .HasPrecision(9, 6);

            entity.Property(u => u.Role)
                  .IsRequired()
                  .HasMaxLength(50)
                  .HasDefaultValue("Donor");

            entity.Property(u => u.NationalId)
                  .HasMaxLength(14);

            entity.HasIndex(u => u.NationalId)
                  .IsUnique()
                  .HasFilter("[NationalId] IS NOT NULL AND [IsDeleted] = 0");

            entity.HasIndex(u => u.Email)
                  .IsUnique()
                  .HasFilter("[IsDeleted] = 0");

            entity.Property(u => u.Gender)
                  .HasConversion<string>()
                  .HasMaxLength(10);

            entity.Property(u => u.IsActive)
                  .HasDefaultValue(true);

            entity.Property(u => u.TokenVersion)
                  .HasDefaultValue(1);

            entity.Property(u => u.PasswordResetToken)
                  .HasMaxLength(100);

            entity.Property(u => u.RefreshToken)
                  .HasMaxLength(256);

            entity.Property(u => u.IsRefreshTokenRevoked)
                  .HasDefaultValue(false);

            entity.Property(u => u.MedicalHistory)
                  .HasMaxLength(2000);

            entity.Property(u => u.EmergencyContact)
                  .HasMaxLength(200);

            entity.HasOne(u => u.Hospital)
                  .WithMany(h => h.StaffUsers)
                  .HasForeignKey(u => u.HospitalId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // ───── RefreshToken Configuration ─────
        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.Property(rt => rt.Token)
                  .IsRequired()
                  .HasMaxLength(256);

            entity.HasIndex(rt => rt.Token)
                  .IsUnique();

            entity.Property(rt => rt.JwtId)
                  .HasMaxLength(128);

            entity.Property(rt => rt.ReplacedByToken)
                  .HasMaxLength(256);

            entity.Property(rt => rt.ReasonRevoked)
                  .HasMaxLength(256);

            entity.Property(rt => rt.CreatedByIp)
                  .HasMaxLength(50);

            entity.Property(rt => rt.RevokedByIp)
                  .HasMaxLength(50);

            entity.HasOne(rt => rt.User)
                  .WithMany(u => u.RefreshTokens)
                  .HasForeignKey(rt => rt.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BloodInventory>(entity =>
        {
            entity.HasIndex(bi => new { bi.HospitalId, bi.BloodType })
                  .IsUnique()
                  .HasFilter("[IsDeleted] = 0");
        });

        modelBuilder.Entity<Hospital>(entity =>
        {
            entity.Property(h => h.Id)
                  .ValueGeneratedNever();

            entity.Property(h => h.City)
                  .HasMaxLength(100)
                  .HasDefaultValue(string.Empty);

            entity.Property(h => h.Status)
                  .IsRequired()
                  .HasMaxLength(20)
                  .HasDefaultValue("Approved");

            entity.Property(h => h.BedsCount)
                  .HasDefaultValue(0);
        });

        modelBuilder.Entity<BloodBatch>(entity =>
        {
            entity.Property(bb => bb.BloodType)
                  .IsRequired()
                  .HasMaxLength(5);

            // RowVersion maps to SQL Server rowversion / timestamp column
            entity.Property(bb => bb.RowVersion)
                  .IsRowVersion()
                  .IsConcurrencyToken();

            entity.HasIndex(bb => new { bb.HospitalId, bb.BloodType, bb.ExpiresAtUtc });

            entity.HasOne(bb => bb.Hospital)
                  .WithMany()
                  .HasForeignKey(bb => bb.HospitalId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DonationRequest>(entity =>
        {
            entity.Property(dr => dr.Latitude)
                  .HasPrecision(9, 6);

            entity.Property(dr => dr.Longitude)
                  .HasPrecision(9, 6);

            entity.Property(dr => dr.QrToken)
                  .HasMaxLength(100);

            // RowVersion maps to SQL Server rowversion / timestamp column
            entity.Property(dr => dr.RowVersion)
                  .IsRowVersion()
                  .IsConcurrencyToken();

            // Avoid multiple cascade delete paths in SQL Server
            entity.HasOne(dr => dr.User)
                  .WithMany(u => u.DonationRequests)
                  .HasForeignKey(dr => dr.UserId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(dr => dr.Hospital)
                  .WithMany()
                  .HasForeignKey(dr => dr.HospitalId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<BloodDonation>(entity =>
        {
            // RowVersion maps to SQL Server rowversion / timestamp column
            entity.Property(bd => bd.RowVersion)
                  .IsRowVersion()
                  .IsConcurrencyToken();

            entity.HasOne(bd => bd.DonationRequest)
                  .WithMany(dr => dr.Donations)        // ← wire inverse nav to avoid shadow FK
                  .HasForeignKey(bd => bd.DonationRequestId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(bd => bd.VerifiedByHospital)
                  .WithMany(h => h.VerifiedDonations)
                  .HasForeignKey(bd => bd.VerifiedByHospitalId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(bd => bd.AppointmentSlot)
                  .WithMany()
                  .HasForeignKey(bd => bd.AppointmentSlotId)
                  .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(bd => bd.TargetHospital)
                  .WithMany()
                  .HasForeignKey(bd => bd.TargetHospitalId)
                  .OnDelete(DeleteBehavior.NoAction);

            entity.HasIndex(d => d.UserId)
                  .HasFilter("[Status] IN ('Pending', 'Scheduled', 'In-Transit', 'Active') AND [IsDeleted] = 0")
                  .IsUnique();

            entity.HasIndex(d => d.DonationRequestId)
                  .HasFilter("[DonationRequestId] IS NOT NULL AND [Status] IN ('Pending', 'Scheduled', 'In-Transit', 'Active') AND [IsDeleted] = 0")
                  .IsUnique();

            entity.HasIndex(d => d.AppointmentSlotId)
                  .HasFilter("[AppointmentSlotId] IS NOT NULL AND [IsDeleted] = 0")
                  .IsUnique();
        });

        // ───── Notification ─────────────────────────────────────────────────────────
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.Property(n => n.Title).IsRequired().HasMaxLength(200);
            entity.Property(n => n.Message).IsRequired().HasMaxLength(1000);

            // Cascade: deleting a user removes their notifications (no orphan rows)
            entity.HasOne(n => n.User)
                  .WithMany(u => u.Notifications)
                  .HasForeignKey(n => n.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // ───── AppointmentSlot ───────────────────────────────────────────────────────
        modelBuilder.Entity<AppointmentSlot>(entity =>
        {
            entity.Property(s => s.DonorName).HasMaxLength(200);
            entity.Property(s => s.DonorPhone).HasMaxLength(20);

            // RowVersion maps to SQL Server rowversion / timestamp column
            entity.Property(s => s.RowVersion)
                  .IsRowVersion()
                  .IsConcurrencyToken();

            entity.HasIndex(s => new { s.HospitalId, s.SlotStartUtc });

            entity.HasOne(s => s.Hospital)
                  .WithMany()
                  .HasForeignKey(s => s.HospitalId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.DonorUser)
                  .WithMany()
                  .HasForeignKey(s => s.DonorUserId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // ───── AiConversation & AiMessage ───────────────────────────────────────────
        modelBuilder.Entity<AiConversation>(entity =>
        {
            entity.Property(c => c.Title)
                  .HasMaxLength(100);

            entity.HasIndex(c => c.UserId);

            entity.HasOne(c => c.User)
                  .WithMany()
                  .HasForeignKey(c => c.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiMessage>(entity =>
        {
            entity.Property(m => m.Role)
                  .IsRequired()
                  .HasMaxLength(20);

            entity.Property(m => m.Content)
                  .IsRequired()
                  .HasMaxLength(8000);

            entity.HasIndex(m => new { m.ConversationId, m.CreatedAt });

            entity.HasOne(m => m.Conversation)
                  .WithMany(c => c.Messages)
                  .HasForeignKey(m => m.ConversationId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SosAlert>(entity =>
        {
            entity.Property(s => s.Latitude).HasPrecision(9, 6);
            entity.Property(s => s.Longitude).HasPrecision(9, 6);
            entity.Property(s => s.BloodType).HasMaxLength(5);
            entity.Property(s => s.Status).IsRequired().HasMaxLength(30);
            entity.Property(s => s.Notes).HasMaxLength(500);

            entity.HasOne(s => s.User)
                  .WithMany()
                  .HasForeignKey(s => s.UserId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Campaign>(entity =>
        {
            entity.Property(c => c.Title).IsRequired().HasMaxLength(200);
            entity.Property(c => c.Description).IsRequired().HasMaxLength(2000);
            entity.Property(c => c.Location).IsRequired().HasMaxLength(300);
            entity.Property(c => c.BannerImageUrl).HasMaxLength(500);

            entity.HasOne(c => c.Hospital)
                  .WithMany()
                  .HasForeignKey(c => c.HospitalId)
                  .OnDelete(DeleteBehavior.SetNull);
        });
    }

    /// <summary>
    /// Overrides SaveChangesAsync to automatically stamp audit fields and soft-delete dates.
    /// </summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyAuditInfo();
        return base.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Overrides SaveChanges to automatically stamp audit fields and soft-delete dates.
    /// </summary>
    public override int SaveChanges()
    {
        ApplyAuditInfo();
        return base.SaveChanges();
    }

    /// <summary>
    /// Scans the ChangeTracker for added/modified entities and stamps
    /// CreatedAt, UpdatedAt, and soft-delete timestamps automatically.
    /// </summary>
    private void ApplyAuditInfo()
    {
        var entries = ChangeTracker.Entries<BaseEntity>();

        foreach (var entry in entries)
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = DateTime.UtcNow;
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = DateTime.UtcNow;

                    // If the entity was just soft-deleted, stamp the deletion time
                    if (entry.Entity.IsDeleted && !entry.OriginalValues.GetValue<bool>(nameof(BaseEntity.IsDeleted)))
                    {
                        entry.Entity.DeletedAt = DateTime.UtcNow;
                    }
                    break;
            }
        }
    }
}
