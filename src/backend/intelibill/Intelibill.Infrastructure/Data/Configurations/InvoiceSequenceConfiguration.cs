using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class InvoiceSequenceConfiguration : IEntityTypeConfiguration<InvoiceSequence>
{
    public void Configure(EntityTypeBuilder<InvoiceSequence> builder)
    {
        builder.ToTable("invoice_sequences", table =>
            table.HasCheckConstraint(
                "ck_invoice_sequences_document_nature",
                "document_nature IN ('Invoice', 'CreditNote', 'DebitNote')"));

        builder.HasKey(sequence => sequence.Id);

        builder.Property(sequence => sequence.ShopId)
            .IsRequired();

        builder.Property(sequence => sequence.FiscalYearStart)
            .IsRequired();

        builder.Property(sequence => sequence.NextNumber)
            .IsRequired();

        builder.Property(sequence => sequence.Prefix)
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(sequence => sequence.SeriesCode)
            .HasMaxLength(InvoiceNumberFormat.MaxSeriesCodeLength)
            .IsRequired();

        builder.Property(sequence => sequence.SellerRegistrationKey)
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(sequence => sequence.Nature)
            .HasColumnName("document_nature")
            .HasConversion<string>()
            .HasMaxLength(16)
            .HasDefaultValue(DocumentNature.Invoice)
            .IsRequired();

        // One counter per shop, year and series; and a series belongs to one shop per registration,
        // so branches sharing a GSTIN cannot issue the same number.
        builder.HasIndex(sequence => new { sequence.ShopId, sequence.FiscalYearStart, sequence.SeriesCode })
            .IsUnique();

        builder.HasIndex(sequence => new { sequence.SellerRegistrationKey, sequence.FiscalYearStart, sequence.SeriesCode })
            .IsUnique();

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(sequence => sequence.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
