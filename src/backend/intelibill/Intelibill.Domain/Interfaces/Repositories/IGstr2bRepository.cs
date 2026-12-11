using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IGstr2bRepository
{
    Task<Gstr2bImport?> GetCurrentForUpdateAsync(Gstr2bPeriodKey key, CancellationToken ct);
    Task<Gstr2bImportHeader?> GetCurrentAsync(Gstr2bPeriodKey key, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bImportHeader>> ListVersionsAsync(Gstr2bPeriodKey key, int limit, CancellationToken ct);
    void AddImport(Gstr2bImport import, IReadOnlyList<Gstr2bLine> lines);
    Task<IReadOnlyList<Gstr2bLine>> ListLinesAsync(Gstr2bPeriodKey key, Guid importId, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bLine>> ListLinesByIdsAsync(
        Gstr2bPeriodKey key, Guid importId, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bLine>> ListHistoricalLinesByIdsAsync(
        Gstr2bPeriodKey key, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bLine>> ListLinesByMatchKeyAsync(
        Gstr2bPeriodKey key, Guid importId, string matchKey, int limit, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bLine>> ListUnpairedLinesForSupplierAsync(
        Gstr2bPeriodKey key, Guid importId, string supplierGstin, Gstr2bDocumentKind kind, int limit, CancellationToken ct);
    Task<bool> HasBookChangesAsync(Gstr2bPeriodKey key, DateTimeOffset since, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bBookCandidate>> ListBookCandidatesAsync(Gstr2bPeriodKey key, int limit, CancellationToken ct);
    Task<Gstr2bBookCandidate?> GetBookAsync(Gstr2bPeriodKey key, Guid billId, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bBookCandidate>> ListBooksByIdsAsync(
        Gstr2bPeriodKey key, IReadOnlyCollection<Guid> billIds, CancellationToken ct);

    Task ReplaceMatchesAsync(Gstr2bPeriodKey key, Guid importId, IReadOnlyList<Gstr2bMatch> matches, CancellationToken ct);
#pragma warning disable IB1004 // Preserve interface and implementation signatures.
    Task<Gstr2bPage<Gstr2bMatch>> ListMatchesAsync(
        Gstr2bPeriodKey key, Guid importId, Gstr2bMatchOutcome? outcome, string? supplierGstin,
        int offset, int limit, CancellationToken ct);
#pragma warning restore IB1004

    Task<IReadOnlyList<Gstr2bMatch>> ListMatchesForSubjectsAsync(
        Gstr2bPeriodKey key, Guid importId, Guid? lineId, Guid? billId, CancellationToken ct);

    Task<IReadOnlyList<Gstr2bMatchCount>> GetMatchCountsAsync(Gstr2bPeriodKey key, Guid importId, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bMatchCase>> ListCasesForUpdateAsync(Gstr2bPeriodKey key, int limit, CancellationToken ct);
    Task<Gstr2bPeriodKey?> GetCasePeriodAsync(Guid shopId, string recipientGstin, Guid caseId, CancellationToken ct);
    Task<Gstr2bMatchCase?> GetCaseForUpdateAsync(Gstr2bPeriodKey key, Guid caseId, CancellationToken ct);
    Task<Gstr2bMatchCase?> GetCaseAsync(Gstr2bPeriodKey key, Guid caseId, CancellationToken ct);
#pragma warning disable IB1004 // Preserve interface and implementation signatures.
    Task<Gstr2bPage<Gstr2bMatchCase>> ListCasesAsync(
        Gstr2bPeriodKey key, Gstr2bCaseStatus? status, Gstr2bMatchOutcome? outcome, string? supplierGstin,
        int offset, int limit, CancellationToken ct);
#pragma warning restore IB1004

    Task<IReadOnlyList<Gstr2bMatchCase>> ListCasesForReviewAsync(
        Gstr2bPeriodKey key, Gstr2bReviewSubjects subjects, CancellationToken ct);
    Task<int> CountOpenCasesAsync(Gstr2bPeriodKey key, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bMatchCaseEvent>> ListCaseEventsAsync(Gstr2bPeriodKey key, Guid caseId, int limit, CancellationToken ct);
    Task<IReadOnlyList<Gstr2bReviewedSelection>> ListConfirmedSelectionsAsync(
        Gstr2bPeriodKey key, IReadOnlyCollection<Guid> caseIds, CancellationToken ct);
    void AddCase(Gstr2bMatchCase matchCase);
    void AddCaseEvent(Gstr2bMatchCaseEvent caseEvent);
}

public sealed record Gstr2bImportHeader(
    Guid Id,
    int ImportVersion,
    bool IsCurrent,
    Gstr2bSourceFormat SourceFormat,
    string? SchemaVersion,
    DateOnly? GeneratedOn,
    string ContentSha256,
    int DocumentCount,
    Gstr2bAmounts Totals,
    Guid ImportedBy,
    DateTimeOffset ImportedAt,
    DateTimeOffset LastMatchedAt,
    DateTimeOffset? SupersededAt);

public sealed record Gstr2bPage<T>(IReadOnlyList<T> Items, int Total);
public sealed record Gstr2bMatchCount(Gstr2bMatchOutcome Outcome, int Count);
public sealed record Gstr2bReviewedSelection(Guid CaseId, Guid LineId);

public sealed record Gstr2bReviewSubjects(
    IReadOnlyCollection<string> MatchKeys, IReadOnlyCollection<Guid> LineIds, IReadOnlyCollection<Guid> BillIds);
