using System.Text.Json;
using Intelibill.Domain.Enums;

namespace Intelibill.Api.Controllers;

public sealed record Gstr2bImportRequest(string? OperationId, string? Period, string? Format, JsonElement Document);

public sealed record Gstr2bRematchRequest(string? OperationId);

public sealed record Gstr2bCaseActionRequest(
    string? OperationId,
    uint ExpectedVersion,
    Gstr2bCaseAction Action,
    string? Reason,
    Guid? SupplierBillId,
    Guid? Gstr2bLineId,
    Gstr2bIneligibilityReason? IneligibilityReason);

public sealed record Gstr2bPageRequest(int Page = 1, int PageSize = 50, Gstr2bMatchOutcome? Outcome = null);

public sealed record Gstr2bCasePageRequest(
    int Page = 1,
    int PageSize = 50,
    Gstr2bMatchOutcome? Outcome = null,
    Gstr2bCaseStatus? Status = null,
    string? SupplierGstin = null);

internal static class Gstr2bUploadLimits
{
    internal const long MaxBodyBytes = 16L * 1024 * 1024;
}
