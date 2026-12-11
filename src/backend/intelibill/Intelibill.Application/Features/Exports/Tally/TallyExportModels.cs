using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;

namespace Intelibill.Application.Features.Exports.Tally;

public enum TallyExportScope { Masters, Vouchers, All, OpeningBalances }
public enum TallyExportMode { OnlyNew, Full }
public enum TallyExportAction { Create, Alter, Cancel }

public sealed record TallyLedgerMappingDto(string Role, string Qualifier, string LedgerName, string ParentGroup);

public sealed record TallyProfileDto(
    string? CompanyName,
    string InvoiceMode,
    string WalkInHandling,
    string SalesLedgerMode,
    string DefaultGodownName,
    IReadOnlyDictionary<string, string> VoucherTypeNames,
    int Version,
    IReadOnlyList<TallyLedgerMappingDto> Mappings);

public sealed record TallyProfileUpdate(
    string? CompanyName,
    string InvoiceMode,
    string WalkInHandling,
    string SalesLedgerMode,
    string DefaultGodownName,
    Dictionary<string, string>? VoucherTypeNames,
    int Version);

public sealed record TallyLedgerMappingsUpdate(int Version, IReadOnlyList<TallyLedgerMappingDto> Mappings);

public sealed record TallyExportSelection(DateOnly From, DateOnly To, string Scope, string Mode);

public sealed record TallyExportFile(
    byte[] Content,
    string ContentType,
    string FileName,
    int MasterCount,
    int VoucherCount,
    int AlterCount,
    int CancelCount,
    Guid? BatchId = null);

public sealed record TallyExportHistoryItem(
    Guid Id,
    string Scope,
    string Mode,
    DateOnly From,
    DateOnly To,
    DateTimeOffset RequestedAt,
    int MasterCount,
    int VoucherCount,
    int AlterCount,
    int CancelCount,
    string FileName,
    bool CanDownload);

public sealed record TallyExportHistory(IReadOnlyList<TallyExportHistoryItem> Items, string? NextCursor);

public sealed record TallySupplementalResult(
    IReadOnlyList<AccountingVoucher> Vouchers,
    IReadOnlySet<string> VoidedRemoteIds,
    int SourceRows);

public interface ITallySupplementalVouchers
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    Task<ErrorOr<TallySupplementalResult>> ReadAsync(
        Guid shopId,
        DateOnly from,
        DateOnly toInclusive,
        DateTimeOffset requestedAt,
        TallyLedgerResolver ledgers,
        int remainingSourceRows,
        CancellationToken ct);
#pragma warning restore IB1004
}
