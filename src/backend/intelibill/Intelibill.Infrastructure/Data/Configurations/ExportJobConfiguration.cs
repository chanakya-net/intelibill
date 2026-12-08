using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ExportJobConfiguration : IEntityTypeConfiguration<ExportJob>
{
    public void Configure(EntityTypeBuilder<ExportJob> builder)
    {
        builder.ToTable("export_jobs", table =>
        {
            table.HasCheckConstraint("ck_export_jobs_kind", "kind BETWEEN 1 AND 9");
            table.HasCheckConstraint("ck_export_jobs_state", "state BETWEEN 1 AND 5");
            table.HasCheckConstraint("ck_export_jobs_attempt_count", "attempt_count >= 0");
            table.HasCheckConstraint("ck_export_jobs_size_bytes", "size_bytes IS NULL OR size_bytes >= 0");
        });

        builder.HasKey(job => job.Id);
        ConfigureProperties(builder);
        ConfigureRelationshipsAndIndexes(builder);
    }

    private static void ConfigureProperties(EntityTypeBuilder<ExportJob> builder)
    {
        builder.Property(job => job.Kind).HasConversion<int>();
        builder.Property(job => job.State).HasConversion<int>();
        builder.Property(job => job.OperationKey).HasMaxLength(ExportJob.MaxOperationKeyLength).IsRequired();
        builder.Property(job => job.ParametersJson).HasColumnType("jsonb").IsRequired();
        builder.Property(job => job.StorageKey).HasMaxLength(ExportJob.MaxStorageKeyLength);
        builder.Property(job => job.FileName).HasMaxLength(ExportJob.MaxFileNameLength);
        builder.Property(job => job.ContentType).HasMaxLength(ExportJob.MaxContentTypeLength);
        builder.Property(job => job.ContentSha256).HasMaxLength(64);
        builder.Property(job => job.ResultMetadataJson).HasColumnType("jsonb");
        builder.Property(job => job.ErrorCode).HasMaxLength(ExportJob.MaxErrorCodeLength);
        builder.Property(job => job.ErrorMessage).HasMaxLength(ExportJob.MaxErrorMessageLength);
    }

    private static void ConfigureRelationshipsAndIndexes(EntityTypeBuilder<ExportJob> builder)
    {
        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(job => job.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(job => job.RequestedBy)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(job => new { job.ShopId, job.CreatedAt, job.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_export_jobs_shop_id_created_at_id");

        builder.HasIndex(job => new { job.ShopId, job.OperationKey })
            .IsUnique()
            .HasDatabaseName("ux_export_jobs_shop_id_operation_key");

        builder.HasIndex(job => new { job.ShopId, job.State, job.CreatedAt })
            .HasFilter("state IN (1, 2)")
            .HasDatabaseName("ix_export_jobs_shop_id_state_created_at");

        builder.HasIndex(job => new { job.ShopId, job.ExpiresAt })
            .HasFilter("state = 3 AND expires_at IS NOT NULL")
            .HasDatabaseName("ix_export_jobs_shop_id_expires_at");
    }
}
