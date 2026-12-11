using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public sealed record TillSettlementEvidence(TillSettlementDisposition Disposition, TenderLine? Tender, string Reason)
{
    public ErrorOr<Success> Validate()
    {
        if (!Enum.IsDefined(Disposition) || string.IsNullOrWhiteSpace(Reason) || Reason.Trim().Length > 500)
        {
            return Errors.Till.SettlementEvidenceInvalid;
        }

        if (Disposition == TillSettlementDisposition.NoPhysicalMovement)
        {
            return Tender is null ? Result.Success : Errors.Till.SettlementEvidenceInvalid;
        }

        return Tender is null ? Errors.Till.TenderRequired : Tender.Validate();
    }
}
