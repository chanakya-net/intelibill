using ErrorOr;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Provider finance attention queue, version 1. Lists current unresolved P03/P06 finance facts and typed links to the
/// existing authorized workflows. Missing invoice-issuance policy inputs are always explicit, never silently defaulted.
/// </summary>
public sealed record FinanceAttentionV1(
    int SchemaVersion,
    string Scope,
    Guid? AccountId,
    string? Kind,
    DateTimeOffset EvaluatedAt,
    InvoiceIssuancePolicyV1 InvoiceIssuancePolicy,
    FinanceAttentionCountsV1 Counts,
    FinanceAttentionItemV1[] Items,
    string? NextCursor);

public sealed record InvoiceIssuancePolicyV1(
    string Status,
    string? TargetDuration)
{
    public const string Configured = "Configured";
    public const string NotConfigured = "NotConfigured";
    public const string Invalid = "Invalid";
}

public sealed record FinanceAttentionCountsV1(
    int Total,
    int UnknownCapture,
    int UnmatchedMoney,
    int RefundAttention,
    int MissingInvoice);

/// <summary>One unresolved finance attention item, keyed by <c>(SourceAt, ItemKind, ItemId)</c>.</summary>
public sealed record FinanceAttentionItemV1(
    string ItemKind,
    Guid ItemId,
    Guid AccountId,
    Guid OrderId,
    Guid? AttemptId,
    Guid? CaseId,
    Guid? RefundRequestId,
    DateTimeOffset SourceAt,
    DateTimeOffset? DueAt,
    string Status,
    string? Detail,
    string AmountPaise,
    string Currency,
    FinanceAttentionActionV1 Action);

/// <summary>Typed workflow reference mapped locally to an existing admin route; carries no raw URL or authority.</summary>
public sealed record FinanceAttentionActionV1(
    string Kind,
    Guid AccountId,
    Guid? OrderId,
    Guid? CaseId,
    Guid? RefundRequestId);

public static class FinanceAttentionKinds
{
    public const string UnknownCapture = "UnknownCapture";
    public const string UnmatchedMoney = "UnmatchedMoney";
    public const string RefundAttention = "RefundAttention";
    public const string MissingInvoice = "MissingInvoice";

    public static readonly string[] All =
    [
        UnknownCapture,
        UnmatchedMoney,
        RefundAttention,
        MissingInvoice,
    ];
}

public static class FinanceAttentionActionKinds
{
    public const string InspectPayment = "InspectPayment";
    public const string ReviewUnmatchedMoney = "ReviewUnmatchedMoney";
    public const string ReconcileRefund = "ReconcileRefund";
    public const string UploadAccountingInvoice = "UploadAccountingInvoice";
}

/// <summary>Raw query values exactly as received, validated only after the caller is authorized.</summary>
public sealed record FinanceAttentionRequest(
    string? AccountId,
    string? Kind,
    string? Limit,
    string? After);

/// <summary>Normalized policy snapshot evaluated once per read.</summary>
public sealed record InvoiceIssuanceTargetSnapshot(
    string Status,
    TimeSpan? Target,
    string? TargetDuration)
{
    public InvoiceIssuancePolicyV1 ToContract() => new(Status, TargetDuration);
}

public interface IInvoiceIssuanceTargetPolicy
{
    InvoiceIssuanceTargetSnapshot Read();
}

/// <summary>Normalized selection for a single repeatable-read attention page.</summary>
public sealed record FinanceAttentionFilter(
    Guid Admin,
    Guid Session,
    Guid? Account,
    string? Kind,
    DateTimeOffset EvaluatedAt,
    InvoiceIssuanceTargetSnapshot Policy);

public sealed record FinanceAttentionKey(
    DateTimeOffset SourceAt,
    string ItemKind,
    Guid ItemId);

public sealed record FinanceAttentionRow(
    string ItemKind,
    Guid ItemId,
    Guid AccountId,
    Guid OrderId,
    Guid? AttemptId,
    Guid? CaseId,
    Guid? RefundRequestId,
    DateTimeOffset SourceAt,
    DateTimeOffset? DueAt,
    string Status,
    string? Detail,
    long AmountPaise,
    string Currency);

public sealed record FinanceAttentionCountRow(
    string ItemKind,
    int Count);

public sealed record FinanceAttentionSelectionRead(
    string Fence,
    IReadOnlyList<FinanceAttentionCountRow> Counts);

/// <summary>
/// Reads only through the restricted <c>finance_attention_facts</c> projection in the caller's repeatable-read
/// transaction. Any refusal by the SQL session check answers the ended-session error instead of leaking facts.
/// </summary>
public interface IFinanceAttentionReader
{
    Task<ErrorOr<FinanceAttentionSelectionRead>> ReadSelectionAsync(
        FinanceAttentionFilter filter,
        CancellationToken ct);

    Task<ErrorOr<IReadOnlyList<FinanceAttentionRow>>> ReadPageAsync(
        FinanceAttentionFilter filter,
        FinanceAttentionKey? after,
        int take,
        CancellationToken ct);
}

public static class FinanceAttentionErrors
{
    public static Error InvalidFilter => Error.Validation(
        "Reporting.InvalidAttentionFilter",
        "Choose a supported finance attention category and a valid account.");
}
