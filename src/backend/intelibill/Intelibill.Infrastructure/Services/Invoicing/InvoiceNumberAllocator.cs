using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using DomainErrors = Intelibill.Domain.Common.Errors;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Infrastructure.Services.Invoicing;

/// <summary>
/// Opens the series row on first use and locks it (<c>FOR UPDATE</c>) for the rest of the caller's
/// transaction, so concurrent postings, offline reservations and owner series claims run one at a time.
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
        {
            return range.Errors;
        }

        return InvoiceNumberFormat.Format(range.Value.Prefix, range.Value.Start);
    }

    public async Task<ErrorOr<ReservedInvoiceRange>> ReserveRangeAsync(
        InvoiceSeriesKey series,
        int count,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var sequenceOrError = await EnsureAndLockSequenceAsync(series, checkHistoricalPrefixes: false, cancellationToken);
        if (sequenceOrError.IsError)
        {
            return sequenceOrError.Errors;
        }

        var sequence = sequenceOrError.Value;
        if ((long)sequence.NextNumber + count - 1 > InvoiceNumberFormat.Capacity(sequence.Prefix))
        {
            return Errors.Invoice.SeriesExhausted;
        }

        var (start, end) = sequence.ReserveBlock(count);
        return new ReservedInvoiceRange(sequence.Id, sequence.Prefix, start, end);
    }

    public async Task<ErrorOr<ClaimedInvoiceSeries>> ClaimSeriesAsync(
        InvoiceSeriesKey series,
        CancellationToken cancellationToken)
    {
        var sequenceOrError = await EnsureAndLockSequenceAsync(series, checkHistoricalPrefixes: true, cancellationToken);
        if (sequenceOrError.IsError)
        {
            return sequenceOrError.Errors;
        }

        var sequence = sequenceOrError.Value;
        if (sequence.NextNumber > InvoiceNumberFormat.Capacity(sequence.Prefix))
        {
            return Errors.Invoice.SeriesExhausted;
        }

        return new ClaimedInvoiceSeries(sequence.Id, sequence.Prefix, sequence.NextNumber);
    }

    private async Task<ErrorOr<InvoiceSequence>> EnsureAndLockSequenceAsync(
        InvoiceSeriesKey series,
        bool checkHistoricalPrefixes,
        CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Invoice numbers are allocated inside the posting transaction.");
        }

        if (series.Nature != DocumentNature.DebitNote && InvoiceNumberFormat.IsReservedInternalSeriesCode(series.SeriesCode))
        {
            return series.Nature == DocumentNature.CreditNote
                ? DomainErrors.TaxProfile.CreditNoteSeriesCodeInvalid
                : DomainErrors.TaxProfile.InvoiceSeriesCodeInvalid;
        }

        // A commercial purchase series is per shop. Its internal code stays outside the editable invoice series space.
        var code = series.Nature == DocumentNature.DebitNote
            ? InvoiceNumberFormat.ReservedPurchaseDebitNoteSeriesCode
            : series.SeriesCode;
        var prefix = InvoiceNumberFormat.Prefix(code, series.FiscalYear);

        if (checkHistoricalPrefixes)
        {
            var existing = await LockExistingSequenceAsync(series, cancellationToken);
            if (existing is not null)
            {
                return ValidateLockedSequence(existing, series);
            }

            if (await HasHistoricalPrefixUseAsync(series, prefix, cancellationToken))
            {
                return Errors.Invoice.SeriesRegistrationChanged;
            }
        }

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

        var sequence = await LockExistingSequenceAsync(series, cancellationToken);
        if (sequence is null)
        {
            // Every shop starts on the same default credit note series, so name the setting the owner must change.
            return series.Nature == DocumentNature.CreditNote
                ? Errors.Invoice.CreditNoteSeriesRegisteredToAnotherShop
                : Errors.Invoice.SeriesRegisteredToAnotherShop;
        }

        return ValidateLockedSequence(sequence, series);
    }

    private Task<InvoiceSequence?> LockExistingSequenceAsync(InvoiceSeriesKey series, CancellationToken cancellationToken) =>
        context.InvoiceSequences
            .Where(row => row.ShopId == series.ShopId
                && row.FiscalYearStart == series.FiscalYear.StartYear
                && row.SeriesCode == series.SeriesCode)
            .ForUpdate()
            .SingleOrDefaultAsync(cancellationToken);

    private static ErrorOr<InvoiceSequence> ValidateLockedSequence(InvoiceSequence sequence, InvoiceSeriesKey series)
    {
        if (sequence.Nature != series.Nature)
        {
            return Errors.Invoice.SeriesNatureConflict;
        }

        if (!string.Equals(sequence.SellerRegistrationKey, series.SellerRegistrationKey, StringComparison.Ordinal))
        {
            return Errors.Invoice.SeriesRegistrationChanged;
        }

        return sequence;
    }

    private async Task<bool> HasHistoricalPrefixUseAsync(
        InvoiceSeriesKey series,
        string prefix,
        CancellationToken cancellationToken)
    {
        var hasSale = await context.Sales
            .AsNoTracking()
            .AnyAsync(
                s => s.ShopId == series.ShopId && s.InvoiceNumber.StartsWith(prefix),
                cancellationToken);
        if (hasSale)
        {
            return true;
        }

        return await context.InvoiceLeases
            .AsNoTracking()
            .AnyAsync(
                l => l.ShopId == series.ShopId
                    && l.FiscalYearStart == series.FiscalYear.StartYear
                    && l.Prefix == prefix,
                cancellationToken);
    }
}
