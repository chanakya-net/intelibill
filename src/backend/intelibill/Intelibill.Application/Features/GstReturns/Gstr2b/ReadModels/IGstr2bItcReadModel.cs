using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;

/// <summary>Reconciled book candidates and portal totals for a registration and monthly statement.</summary>
public interface IGstr2bItcReadModel
{
    Task<IReadOnlyList<Gstr2bItcClaim>> ListClaimsAsync(Gstr2bPeriodKey key, CancellationToken ct);
    Task<Gstr2bAutoPopulatedTotals> GetAutoPopulatedTotalsAsync(Gstr2bPeriodKey key, CancellationToken ct);
    Task<Gstr2bItcStatus> GetStatusAsync(Gstr2bPeriodKey key, CancellationToken ct);
}

/// <summary>Eligible frozen book amounts. Reverse-charge amounts require the separate GSTR-3B RCM workflow.</summary>
public sealed record Gstr2bItcClaim(
    Guid SupplierBillId,
    Guid Gstr2bLineId,
    Gstr2bMatchOutcome Outcome,
    bool IsUserConfirmed,
    bool ReverseCharge,
    Gstr2bAmounts EligibleBookAmounts)
{
    public bool IsOrdinaryClaim => !ReverseCharge;
}

public sealed record Gstr2bAutoPopulatedTotals(
    IReadOnlyList<Gstr2bAutoPopulatedBucket> Buckets,
    IReadOnlyList<Gstr2bSection> AmendmentsNeedingPortalSummary);

public sealed record Gstr2bAutoPopulatedBucket(
    Gstr2bSection Section,
    Gstr2bItcAvailability Availability,
    bool ReverseCharge,
    int DocumentCount,
    Gstr2bAmounts Amounts);

public sealed record Gstr2bItcStatus(bool Imported, int? ImportVersion, DateOnly? GeneratedOn, int OpenCaseCount);
