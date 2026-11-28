using ErrorOr;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Provider money report, version 1. Every amount is an exact signed paise integer serialised as a string so no
/// client rounds it. Verified gross, confirmed refunds and net confirmations are evidence; unpaid orders and the
/// forecast are not money received; bank settlement is always reported as unavailable until a settlement source exists.
/// </summary>
public sealed record BillingMoneyReportV1(int SchemaVersion, string Scope, Guid? AccountId, string Currency,
    DateTimeOffset From, DateTimeOffset To, DateTimeOffset EvaluatedAt, MoneySummaryV1 Summary, MoneyFactV1[] Items,
    string? NextCursor);

public sealed record MoneySummaryV1(MoneyTotalV1 VerifiedGross, MoneyTotalV1 ConfirmedRefunds, MoneyAmountV1 NetConfirmed,
    BankSettlementV1 BankSettlement, MoneyStatusTotalV1[] UncertainRefunds, UnpaidOrdersV1 UnpaidOrders,
    ConditionalForecastV1 Forecast);

public sealed record MoneyTotalV1(string AmountPaise, int Count);

public sealed record MoneyAmountV1(string AmountPaise);

/// <summary>Gateway capture or a manual receipt is not proof that money reached the bank.</summary>
public sealed record BankSettlementV1(string Status, string? AmountPaise, string Reason)
{
    public static BankSettlementV1 Unavailable { get; } = new("Unavailable", null, "NoSettlementEvidence");
}

public sealed record MoneyStatusTotalV1(string Status, int Count, string AmountPaise);

public sealed record UnpaidOrdersV1(int Count, string AmountPaise, MoneyStatusTotalV1[] ByStatus);

/// <summary>Only what the still-open, accepted, known-unpaid orders would bring if each were paid in full.</summary>
public sealed record ConditionalForecastV1(string Basis, int Count, string AmountPaise)
{
    public const string IfOpenOrdersPaidInFull = "IfOpenOrdersPaidInFull";
}

/// <summary>One receipt, refund request or accepted unpaid order, keyed by <c>(EventAt, FactKind, FactId)</c>.</summary>
public sealed record MoneyFactV1(string FactKind, Guid FactId, Guid AccountId, Guid OrderId, DateTimeOffset EventAt,
    string Status, string AmountPaise, string Currency, string? Source, DateTimeOffset? ProvenanceAt, string? ProvenanceBasis,
    string? OrderKind, DateTimeOffset? ExpiresAt, int? ShopCount, bool ForecastEligible);

/// <summary>Raw query values exactly as received, validated only after the caller is authorised.</summary>
public sealed record MoneyReportRequest(string? From, string? To, string? Currency, string? AccountId, string? Limit,
    string? After);

/// <summary>A normalised selection; <c>Cutoff</c> is the frozen evaluation instant of the first page.</summary>
public sealed record MoneyReportFilter(Guid Admin, Guid Session, Guid? Account, string Currency, DateTimeOffset From,
    DateTimeOffset To, DateTimeOffset Cutoff);

public sealed record MoneyFactKey(DateTimeOffset EventAt, string FactKind, Guid FactId);

public sealed record MoneyFactRow(string FactKind, Guid FactId, Guid AccountId, Guid OrderId, DateTimeOffset EventAt,
    string Status, long AmountPaise, string Currency, string? Source, DateTimeOffset? ProvenanceAt, string? ProvenanceBasis,
    string? OrderKind, DateTimeOffset? ExpiresAt, int? ShopCount);

public sealed record MoneyTotalRow(string FactKind, string Status, int Count, long AmountPaise);

/// <summary>Reads only through the restricted report projection, in the caller's repeatable-read transaction.</summary>
public interface IBillingMoneyReportReader
{
    Task<string> ReadFenceAsync(MoneyReportFilter filter, CancellationToken ct);

    Task<IReadOnlyList<MoneyTotalRow>> ReadTotalsAsync(MoneyReportFilter filter, CancellationToken ct);

    Task<IReadOnlyList<MoneyFactRow>> ReadPageAsync(MoneyReportFilter filter, MoneyFactKey? after, int take,
        CancellationToken ct);
}

public static class MoneyReportErrors
{
    public static Error FinanceDenied => Error.Forbidden("Reporting.FinanceDenied",
        "Only Billing administrators can read the money report.");
    public static Error InvalidFilter => Error.Validation("Reporting.InvalidFilter",
        "Choose an offset-qualified from and to (from before to, at most 366 days), a supported currency and a valid account.");
}
