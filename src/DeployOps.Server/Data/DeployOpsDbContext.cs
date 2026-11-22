using DeployOps.Server.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DeployOps.Server.Data;

public sealed class DeployOpsDbContext(DbContextOptions<DeployOpsDbContext> options) : DbContext(options)
{
    private sealed class UtcTicksConverter() : ValueConverter<DateTimeOffset, long>(
        v => v.ToUniversalTime().UtcTicks,
        v => new DateTimeOffset(v, TimeSpan.Zero));

    public DbSet<HostEntity> Hosts => Set<HostEntity>();
    public DbSet<ProjectEntity> Projects => Set<ProjectEntity>();
    public DbSet<DeploymentRunEntity> DeploymentRuns => Set<DeploymentRunEntity>();
    public DbSet<DeploymentFileChangeEntity> DeploymentFileChanges => Set<DeploymentFileChangeEntity>();
    public DbSet<AppSettingEntity> AppSettings => Set<AppSettingEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder
            .Properties<DateTimeOffset>()
            .HaveConversion<UtcTicksConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HostEntity>(entity =>
        {
            entity.ToTable("Hosts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(120).IsRequired();
            entity.Property(e => e.Address).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Username).HasMaxLength(120).IsRequired();
            entity.Property(e => e.AuthType).HasMaxLength(32).IsRequired();
        });

        modelBuilder.Entity<ProjectEntity>(entity =>
        {
            entity.ToTable("Projects");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(150).IsRequired();
            entity.Property(e => e.LocalPublishDir).IsRequired();
            entity.Property(e => e.RemoteWorkDir).IsRequired();
            entity.HasOne(e => e.Host)
                .WithMany(h => h.Projects)
                .HasForeignKey(e => e.HostId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DeploymentRunEntity>(entity =>
        {
            entity.ToTable("DeploymentRuns");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64);
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CurrentStage).HasMaxLength(32).IsRequired();
            entity.HasIndex(e => new { e.ProjectId, e.StartedAt });
            entity.HasOne(e => e.Project)
                .WithMany(p => p.DeploymentRuns)
                .HasForeignKey(e => e.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeploymentFileChangeEntity>(entity =>
        {
            entity.ToTable("DeploymentFileChanges");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RunId).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ChangeType).HasMaxLength(24).IsRequired();
            entity.HasIndex(e => e.RunId);
            entity.HasOne(e => e.Run)
                .WithMany(r => r.FileChanges)
                .HasForeignKey(e => e.RunId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppSettingEntity>(entity =>
        {
            entity.ToTable("AppSettings");
            entity.HasKey(e => e.Key);
            entity.Property(e => e.Key).HasMaxLength(128);
        });
    }
}
