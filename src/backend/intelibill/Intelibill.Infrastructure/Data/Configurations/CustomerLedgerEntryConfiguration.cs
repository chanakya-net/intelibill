using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class CustomerLedgerEntryConfiguration : IEntityTypeConfiguration<CustomerLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CustomerLedgerEntry> builder)
    {
        builder.ToTable("customer_ledger_entries", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("ck_customer_ledger_entries_amount_positive", "amount > 0");
            tableBuilder.HasCheckConstraint(
                "ck_customer_ledger_entries_sale_by_type",
                "((entry_type IN ('SALE_DUE', 'SALE_CANCELLATION_CREDIT') AND sale_id IS NOT NULL) OR (entry_type IN "
                    + "('PAYMENT_RECEIVED', 'PAYMENT_REVERSAL') AND sale_id IS NULL) OR entry_type IN ('RETURN_CREDIT', "
                    + "'RETURN_CREDIT_REVERSAL'))");
        });

        builder.HasKey(e => e.Id);
        builder.HasAlternateKey(e => new { e.Id, e.ShopId });

        builder.Property(e => e.ShopId)
            .IsRequired();

        builder.Property(e => e.CustomerId)
            .IsRequired();

        builder.Property(e => e.SaleId);

        builder.Property(e => e.EntryType)
            .HasConversion(e => ToProviderValue(e), value => FromProviderValue(value))
            .HasMaxLength(30)
            .IsRequired();

        builder.Property(e => e.Amount)
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(e => e.EntryDate)
            .IsRequired();

        builder.Property(e => e.Notes)
            .HasMaxLength(255);

        builder.Property(e => e.CreatedBy)
            .IsRequired();

        builder.HasIndex(e => new { e.ShopId, e.CustomerId, e.EntryDate });
        builder.HasIndex(e => new { e.ShopId, e.SaleId, e.EntryType });

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(e => e.ShopId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(e => e.SaleId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static string ToProviderValue(CustomerLedgerEntryType entryType)
    {
        return entryType switch
        {
            CustomerLedgerEntryType.SaleDue => "SALE_DUE",
            CustomerLedgerEntryType.PaymentReceived => "PAYMENT_RECEIVED",
            CustomerLedgerEntryType.ReturnCredit => "RETURN_CREDIT",
            CustomerLedgerEntryType.ReturnCreditReversal => "RETURN_CREDIT_REVERSAL",
            CustomerLedgerEntryType.PaymentReversal => "PAYMENT_REVERSAL",
            CustomerLedgerEntryType.SaleCancellationCredit => "SALE_CANCELLATION_CREDIT",
            _ => throw new ArgumentOutOfRangeException(nameof(entryType), entryType, null)
        };
    }

    private static CustomerLedgerEntryType FromProviderValue(string value)
    {
        return value switch
        {
            "SALE_DUE" => CustomerLedgerEntryType.SaleDue,
            "PAYMENT_RECEIVED" => CustomerLedgerEntryType.PaymentReceived,
            "RETURN_CREDIT" => CustomerLedgerEntryType.ReturnCredit,
            "RETURN_CREDIT_REVERSAL" => CustomerLedgerEntryType.ReturnCreditReversal,
            "PAYMENT_REVERSAL" => CustomerLedgerEntryType.PaymentReversal,
            "SALE_CANCELLATION_CREDIT" => CustomerLedgerEntryType.SaleCancellationCredit,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, null)
        };
    }
}
