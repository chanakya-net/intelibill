using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Infrastructure.Services.Invoicing;

/// <summary>
/// Opens the series row on first use and locks it (<c>FOR UPDATE</c>) for the rest of the caller's
/// transaction, so concurrent postings and offline reservations of one series run one at a time.
/// </summary>
/// <remarks>
/// The insert does nothing on any unique conflict: the row may already be this shop's, or the
/// series may be registered to another shop under the same GSTIN. Row-level security hides other
/// shops' rows, so the second case shows up as no row of this shop's to lock.
/// </remarks>
internal sealed class InvoiceNumberAllocator(ApplicationDbContext context) : IInvoiceNumberAllocator
{
    public async Task<ErrorOr<string>> AllocateAsync(InvoiceSeriesKey series, CancellationToken cancellationToken)
    {
        var range = await ReserveRangeAsync(series, 1, cancellationToken);
        if (range.IsError)
            return range.Errors;

        return InvoiceNumberFormat.Format(range.Value.Prefix, range.Value.Start);
    }

    public async Task<ErrorOr<ReservedInvoiceRange>> ReserveRangeAsync(InvoiceSeriesKey series, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Invoice numbers are allocated inside the posting transaction.");

        // A commercial purchase series is per shop. Its internal code stays outside the editable invoice series space.
        var code = series.Nature == DocumentNature.DebitNote ? "PDN" : series.SeriesCode;
        var prefix = InvoiceNumberFormat.Prefix(code, series.FiscalYear);
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO invoice_sequences
                (id, shop_id, fiscal_year_start, series_code, seller_registration_key, document_nature, next_number, prefix, created_at)
            VALUES ({0}, {1}, {2}, {3}, {4}, {5}, 1, {6}, now())
            ON CONFLICT DO NOTHING;
            """,
            [
                Guid.NewGuid(),
                series.ShopId,
                series.FiscalYear.StartYear,
                series.SeriesCode,
                series.SellerRegistrationKey,
                series.Nature.ToString(),
                prefix,
            ],
            cancellationToken);

        var sequence = await context.InvoiceSequences
            .Where(row => row.ShopId == series.ShopId
            && row.FiscalYearStart == series.FiscalYear.StartYear
            && row.SeriesCode == series.SeriesCode)
            .ForUpdate()
            .SingleOrDefaultAsync(cancellationToken);

        if (sequence is null)
        {
            // Every shop starts on the same default credit note series, so name the setting the owner must change.
            return series.Nature == DocumentNature.CreditNote
                ? Errors.Invoice.CreditNoteSeriesRegisteredToAnotherShop
                : Errors.Invoice.SeriesRegisteredToAnotherShop;
        }
        if (sequence.Nature != series.Nature)
            return Errors.Invoice.SeriesNatureConflict;
        if (!string.Equals(sequence.SellerRegistrationKey, series.SellerRegistrationKey, StringComparison.Ordinal))
            return Errors.Invoice.SeriesRegistrationChanged;
        if ((long)sequence.NextNumber + count - 1 > InvoiceNumberFormat.Capacity(sequence.Prefix))
            return Errors.Invoice.SeriesExhausted;

        var (start, end) = sequence.ReserveBlock(count);
        return new ReservedInvoiceRange(sequence.Id, sequence.Prefix, start, end);
    }
}
