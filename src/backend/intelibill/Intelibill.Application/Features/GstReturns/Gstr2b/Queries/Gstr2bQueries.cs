using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Queries;

public sealed record GetGstr2bImportsQuery(Guid ShopId, Guid Actor, GstReturnMonth Period);

public sealed record GetGstr2bSummaryQuery(Guid ShopId, Guid Actor, GstReturnMonth Period);

public sealed record GetGstr2bMatchesQuery(
    Guid ShopId, Guid Actor, GstReturnMonth Period, Gstr2bMatchOutcome? Outcome, int Page, int PageSize);

public sealed record GetGstr2bCasesQuery(
    Guid ShopId, Guid Actor, GstReturnMonth Period, Gstr2bCaseStatus? Status, Gstr2bMatchOutcome? Outcome,
    string? SupplierGstin, int Page, int PageSize);

public sealed record GetGstr2bCaseQuery(Guid ShopId, Guid Actor, Guid CaseId);

public sealed record ExportGstr2bQuery(Guid ShopId, Guid Actor, GstReturnMonth Period, Gstr2bExportKind Kind);

public enum Gstr2bExportKind { Reconciliation = 1, ImsAdvice = 2 }
