using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public interface IGstr3bSourceReader
{
    Task<Gstr3bSources> ReadAsync(GstReturnPeriodKey key, CancellationToken ct);
}

public sealed record Gstr3bSources(
    GstReturnPeriod? Period, DateOnly Today, IReadOnlyList<Gstr3bOutward> Outward,
    IReadOnlyList<Gstr3bInward> Inward, Gstr3bOutwardComparison OutwardComparison,
    Gstr3bInwardComparison InwardComparison, Gstr3bCaseEvidence Cases,
    IReadOnlyList<Gstr3bAdjustment> Adjustments, int MissingDocuments, int MissingHsn, int NeedsClassReview = 0,
    IReadOnlyList<Gstr3bRcmDocumentDto>? RcmDocuments = null, IReadOnlyDictionary<Guid, Gstr3bAmounts>? RcmClaimCaps = null,
    Gstr3bAmounts VoidedClaimReversals = default);

public sealed record Gstr3bOutward(
    GstSupplyClass SupplyClass, bool Taxable, bool ReverseCharge, string PlaceOfSupply,
    GstBuyerRegistrationType BuyerType, Gstr3bAmounts Amounts);

public sealed record Gstr3bInward(
    GstSupplyClass SupplyClass, SupplierRegistrationType SupplierType, bool Interstate, bool ReverseCharge,
    ItcEligibility Eligibility, Gstr3bAmounts Amounts);

public sealed record Gstr3bOutwardComparison(
    string Source, Gstr3bAmounts Taxable, decimal NilAndExempt, decimal NonGst,
    IReadOnlyDictionary<string, Gstr3bAmounts> UnregisteredPos, bool RegisteredPosUnavailable,
    IReadOnlyDictionary<(string PlaceOfSupply, GstBuyerRegistrationType BuyerType), Gstr3bAmounts>? RegisteredPos = null);

public sealed record Gstr3bInwardComparison(
    Gstr3bStatementDto? Statement, Gstr2bAutoPopulatedTotals? Portal, Gstr3bAmounts EligibleClaims,
    Gstr3bAmounts PermanentReversals, Gstr3bAmounts DeferredCredit, Gstr3bAmounts HeldItc = default,
    IReadOnlyList<Gstr3bClaimDto>? ClaimedCredits = null);

public sealed record Gstr3bCaseEvidence(
    int OpenCount, int OnlyInBooksCount, Gstr3bAmounts OnlyInBooks, Gstr3bAmounts OpenAmounts,
    IReadOnlyList<Gstr3bReclaimSuggestionDto> ReclaimSuggestions, IReadOnlyList<Gstr3bRcmReferenceDto> RcmReferences,
    int? ReclaimSuggestionCount = null);
