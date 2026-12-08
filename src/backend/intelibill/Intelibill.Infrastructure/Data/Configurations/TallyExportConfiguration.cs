using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class TallyExportBatchConfiguration : IEntityTypeConfiguration<TallyExportBatch>
{
    public void Configure(EntityTypeBuilder<TallyExportBatch> builder)
    {
        builder.ToTable("tally_export_batches", table =>
        {
            table.HasCheckConstraint("ck_tally_export_batches_scope", "scope IN ('Masters', 'Vouchers', 'All', 'OpeningBalances')");
            table.HasCheckConstraint("ck_tally_export_batches_mode", "mode IN ('OnlyNew', 'Full')");
        });
        builder.HasKey(batch => batch.Id);
        builder.Property(batch => batch.Sequence).UseIdentityAlwaysColumn();
        builder.HasAlternateKey(batch => new { batch.ShopId, batch.Id });
        builder.HasIndex(batch => new { batch.ShopId, batch.RequestedAt, batch.Id }).IsDescending(false, true, true);
        builder.HasIndex(batch => new { batch.ShopId, batch.CompanyKey, batch.RequestedAt });
        builder.HasOne<Shop>().WithMany().HasForeignKey(batch => batch.ShopId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(batch => batch.CompanyKey).HasMaxLength(100);
        builder.Property(batch => batch.Scope).HasMaxLength(20);
        builder.Property(batch => batch.Mode).HasMaxLength(10);
        builder.Property(batch => batch.ContentSha256).HasMaxLength(64);
        builder.Property(batch => batch.FileName).HasMaxLength(180);
        builder.Property(batch => batch.ContentType).HasMaxLength(50);
        builder.Property(batch => batch.StorageKey).HasMaxLength(120);
    }
}

internal sealed class TallyExportItemConfiguration : IEntityTypeConfiguration<TallyExportItem>
{
    public void Configure(EntityTypeBuilder<TallyExportItem> builder)
    {
        builder.ToTable("tally_export_items", table =>
        {
            table.HasCheckConstraint("ck_tally_export_items_action", "action IN ('Create', 'Alter', 'Cancel')");
            table.HasCheckConstraint("ck_tally_export_items_kind", "record_kind IN ('Master', 'Voucher')");
        });
        builder.HasKey(item => new { item.BatchId, item.RecordKind, item.RemoteId });
        builder.HasIndex(item => new { item.ShopId, item.RecordKind, item.RemoteId, item.BatchId });
        builder.HasOne<TallyExportBatch>()
            .WithMany()
            .HasForeignKey(item => new { item.ShopId, Id = item.BatchId })
            .HasPrincipalKey(batch => new { batch.ShopId, batch.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.RecordKind).HasMaxLength(10);
        builder.Property(item => item.RemoteId).HasMaxLength(64);
        builder.Property(item => item.Action).HasMaxLength(10);
        builder.Property(item => item.ContentSha256).HasMaxLength(64);
        builder.Property(item => item.VoucherNumber).HasMaxLength(180);
        builder.Property(item => item.VoucherType).HasMaxLength(100);
    }
}

internal sealed class TallyLedgerMappingConfiguration : IEntityTypeConfiguration<TallyLedgerMapping>
{
    public void Configure(EntityTypeBuilder<TallyLedgerMapping> builder)
    {
        builder.ToTable("tally_ledger_mappings");
        builder.HasKey(mapping => new { mapping.ShopId, mapping.Role, mapping.Qualifier });
        builder.HasOne<ShopTallySettings>().WithMany().HasForeignKey(mapping => mapping.ShopId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(mapping => mapping.Role).HasMaxLength(32);
        builder.Property(mapping => mapping.Qualifier).HasMaxLength(64);
        builder.Property(mapping => mapping.LedgerName).HasMaxLength(100);
        builder.Property(mapping => mapping.ParentGroup).HasMaxLength(100);
    }
}

internal sealed class TallyPartyLedgerConfiguration : IEntityTypeConfiguration<TallyPartyLedger>
{
    public void Configure(EntityTypeBuilder<TallyPartyLedger> builder)
    {
        builder.ToTable("tally_party_ledgers", table =>
            table.HasCheckConstraint("ck_tally_party_ledgers_kind", "party_kind IN ('Customer', 'Supplier')"));
        builder.HasKey(party => new { party.ShopId, party.PartyKind, party.PartyId });
        builder.HasIndex(party => new { party.ShopId, party.LedgerNameKey }).IsUnique();
        builder.HasOne<TallyExportBatch>()
            .WithMany()
            .HasForeignKey(party => new { party.ShopId, Id = party.FirstExportedBatchId })
            .HasPrincipalKey(batch => new { batch.ShopId, batch.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(party => party.PartyKind).HasMaxLength(10);
        builder.Property(party => party.LedgerName).HasMaxLength(100);
        builder.Property(party => party.LedgerNameKey).HasMaxLength(100);
    }
}
