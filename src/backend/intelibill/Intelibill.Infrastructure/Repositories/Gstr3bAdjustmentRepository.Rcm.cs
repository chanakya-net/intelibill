using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Repositories;

internal sealed partial class Gstr3bAdjustmentRepository
{
    private const long RcmOffsetLockSeed = 93_846_527;

    public async Task<RowLockOutcome> LockRcmSourceAsync(GstReturnPeriodKey key, Guid rcmDocumentId, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
        {
            return RowLockOutcome.Acquired;
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A reverse-charge source lock requires a transaction.");
        }

        var source = FormattableString.Invariant($"{key.ShopId:D}/{key.Gstin}/{rcmDocumentId:D}");
        var previous = await context.ReadLockTimeoutAsync(ct);
        await context.SetLockTimeoutAsync(LockWait.Standard, ct);
        try
        {
            // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
            await context.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended({source}, {RcmOffsetLockSeed}))",
                    ct);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return RowLockOutcome.TimedOut;
        }

        await context.SetLocalConfigAsync("lock_timeout", previous, ct);
        return RowLockOutcome.Acquired;
    }

    public async Task<ErrorOr<Success>> ValidateRcmOffsetAsync(
        GstReturnPeriodKey key, Guid rcmDocumentId, Gstr3bAmounts requested, CancellationToken ct)
    {
        var eligible = await EligibleRcmTaxAsync(key, rcmDocumentId, ct);
        if (eligible.Igst <= 0m && eligible.Cgst <= 0m && eligible.Sgst <= 0m && eligible.Cess <= 0m)
        {
            return Errors.Gstr3b.RcmOffsetSourceUnavailable;
        }

        var claimed = await UsedRcmTaxAsync(key, rcmDocumentId, ct);
        var remaining = eligible - claimed;
        return requested.Igst > Math.Max(remaining.Igst, 0m)
            || requested.Cgst > Math.Max(remaining.Cgst, 0m)
            || requested.Sgst > Math.Max(remaining.Sgst, 0m)
            || requested.Cess > Math.Max(remaining.Cess, 0m)
            ? Errors.Gstr3b.RcmOffsetExceedsEligible
            : Result.Success;
    }

    private Task<Gstr3bAmounts> EligibleRcmTaxAsync(GstReturnPeriodKey key, Guid rcmDocumentId, CancellationToken ct)
    {
        var lastMonth = GstReturnMonth.Of(key.PeriodEnd).Value;
        return context.GstInwardLines.AsNoTracking()
            .Where(line => line.ShopId == key.ShopId && line.RecipientGstin == key.Gstin
                && line.RecipientTaxRegime == TaxRegime.Regular
                && (line.SupplierBillId == rcmDocumentId || line.ExpenseId == rcmDocumentId)
                && line.ReverseCharge && line.ItcEligibility == ItcEligibility.Eligible
                && line.ReturnPeriod <= lastMonth && line.BookingDate <= key.PeriodEnd
                && (line.SupplierRegType != SupplierRegistrationType.Unregistered
                    || (line.ExternalSelfInvoiceNumber != null && line.ExternalSelfInvoiceNumber != ""
                        && line.ExternalSelfInvoiceDate != null)))
            .GroupBy(_ => 1)
            .Select(group => new Gstr3bAmounts(0,
                group.Sum(line => line.Igst), group.Sum(line => line.Cgst),
                group.Sum(line => line.SgstUtgst), group.Sum(line => line.Cess)))
            .SingleOrDefaultAsync(ct);
    }

    private Task<Gstr3bAmounts> UsedRcmTaxAsync(GstReturnPeriodKey key, Guid rcmDocumentId, CancellationToken ct) =>
        (from row in context.Gstr3bAdjustments.AsNoTracking()
         join period in context.GstReturnPeriods.AsNoTracking()
             on new { row.ShopId, Id = row.ReturnPeriodId } equals new { period.ShopId, period.Id }
         where row.ShopId == key.ShopId && period.Gstin == key.Gstin && period.ReturnType == GstReturnType.Gstr3b
             && row.Basis == Gstr3bAdjustmentBasis.RcmOffset && row.RcmDocumentId == rcmDocumentId
         group row by 1 into rows
         select new Gstr3bAmounts(0,
             rows.Sum(row => row.ReversesAdjustmentId == null ? row.Igst : -row.Igst),
             rows.Sum(row => row.ReversesAdjustmentId == null ? row.Cgst : -row.Cgst),
             rows.Sum(row => row.ReversesAdjustmentId == null ? row.Sgst : -row.Sgst),
             rows.Sum(row => row.ReversesAdjustmentId == null ? row.Cess : -row.Cess)))
        .SingleOrDefaultAsync(ct);
}
