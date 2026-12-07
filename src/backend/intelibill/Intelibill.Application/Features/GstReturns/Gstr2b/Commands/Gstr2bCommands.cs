using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Commands;

public sealed record ImportGstr2bCommand(Gstr2bActor Actor, GstReturnMonth Period, string? OperationId, string Json);

public sealed record RematchGstr2bCommand(Gstr2bActor Actor, GstReturnMonth Period, string? OperationId);

public sealed record TakeGstr2bCaseActionCommand(
    Gstr2bActor Actor,
    Guid CaseId,
    string? OperationId,
    uint ExpectedVersion,
    Gstr2bCaseAction Action,
    string? Reason,
    Guid? SupplierBillId,
    Guid? Gstr2bLineId,
    Gstr2bIneligibilityReason? IneligibilityReason);
