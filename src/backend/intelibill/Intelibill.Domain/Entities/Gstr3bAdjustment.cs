using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

/// <summary>An immutable manual worksheet adjustment or an offset of one earlier adjustment.</summary>
public sealed class Gstr3bAdjustment : BaseEntity
{
    public const int MaxReasonLength = 500;
    public const int MaxOffsetReferenceLength = 120;
    private const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public Guid ShopId { get; private set; }
    public Guid ReturnPeriodId { get; private set; }
    public Gstr3bRowCode Row { get; private set; }
    public Gstr3bAdjustmentBasis Basis { get; private set; }
    public decimal? TaxableValue { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Cess { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid CreatedBy { get; private set; }
    public Guid? RcmDocumentId { get; private set; }
    public string? OffsetReference { get; private set; }
    public Guid? ReversesAdjustmentId { get; private set; }
    public Gstr3bAmounts Amounts => new(TaxableValue.GetValueOrDefault(), Igst, Cgst, Sgst, Cess);
    public Gstr3bAmounts EffectiveAmounts => ReversesAdjustmentId.HasValue ? default(Gstr3bAmounts) - Amounts : Amounts;

    private Gstr3bAdjustment() { }

    public static ErrorOr<Gstr3bAdjustment> Record(
        (Guid ShopId, Guid ReturnPeriodId) period,
        (Gstr3bRowCode Row, Gstr3bAdjustmentBasis Basis, Gstr3bAmounts Amounts) adjustment,
        string? reason,
        (Guid Actor, DateTimeOffset Now) audit,
        Guid? rcmDocumentId = null,
        string? offsetReference = null)
    {
        var (shopId, returnPeriodId) = period;
        var (row, basis, amounts) = adjustment;
        var (actor, now) = audit;
        var bases = Gstr3bAdjustmentRules.BasesFor(row);
        if (bases.Count == 0)
        {
            return Errors.Gstr3bAdjustment.RowNotAdjustable;
        }

        if (!bases.Contains(basis))
        {
            return Errors.Gstr3bAdjustment.BasisNotAllowed;
        }

        if (amounts with { TaxableValue = 0 } == default || !Valid(amounts.TaxableValue) || !Valid(amounts.Igst) || !Valid(amounts.Cgst)
            || !Valid(amounts.Sgst) || !Valid(amounts.Cess))
        {
            return Errors.Gstr3bAdjustment.AmountInvalid;
        }

        var reference = offsetReference?.Trim();
        if (basis == Gstr3bAdjustmentBasis.RcmOffset && (!rcmDocumentId.HasValue || rcmDocumentId == Guid.Empty
            || string.IsNullOrEmpty(reference) || reference.Length > MaxOffsetReferenceLength || reference.Contains('\0')))
        {
            return Errors.Gstr3bAdjustment.RcmOffsetEvidenceRequired;
        }

        var result = Create((shopId, returnPeriodId), (row, basis, amounts), reason, actor, now, reverses: null);
        if (!result.IsError)
        {
            var recorded = result.Value;
            if (basis == Gstr3bAdjustmentBasis.RcmOffset)
            {
                recorded.RcmDocumentId = rcmDocumentId;
                recorded.OffsetReference = reference;
            }

            recorded.AddDomainEvent(new Gstr3bAdjustmentRecordedDomainEvent(
                recorded.ShopId,
                recorded.Id,
                recorded.ReturnPeriodId,
                recorded.Row,
                recorded.Basis,
                recorded.TaxableValue,
                recorded.Igst,
                recorded.Cgst,
                recorded.Sgst,
                recorded.Cess,
                recorded.Reason,
                recorded.RcmDocumentId));
        }

        return result;
    }

    public ErrorOr<Gstr3bAdjustment> CreateReversal(Guid actor, DateTimeOffset now, string? reason)
    {
        if (ReversesAdjustmentId.HasValue)
        {
            return Errors.Gstr3bAdjustment.IsReversal;
        }

        var result = Create((ShopId, ReturnPeriodId), (Row, Basis, Amounts), reason, actor, now, Id);
        if (!result.IsError)
        {
            var reversal = result.Value;
            reversal.RcmDocumentId = RcmDocumentId;
            reversal.OffsetReference = OffsetReference;
            reversal.AddDomainEvent(new Gstr3bAdjustmentReversedDomainEvent(
                reversal.ShopId,
                reversal.Id,
                Id,
                reversal.ReturnPeriodId,
                reversal.Row,
                reversal.Basis,
                reversal.TaxableValue,
                reversal.Igst,
                reversal.Cgst,
                reversal.Sgst,
                reversal.Cess,
                reversal.Reason));
        }

        return result;
    }

    private static ErrorOr<Gstr3bAdjustment> Create(
        (Guid ShopId, Guid ReturnPeriodId) period,
        (Gstr3bRowCode Row, Gstr3bAdjustmentBasis Basis, Gstr3bAmounts Amounts) adjustment,
        string? reason,
        Guid actor,
        DateTimeOffset now,
        Guid? reverses)
    {
        var (shopId, returnPeriodId) = period;
        var (row, basis, amounts) = adjustment;
        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxReasonLength)
        {
            return Errors.Gstr3bAdjustment.ReasonRequired;
        }

        return new Gstr3bAdjustment
        {
            ShopId = shopId,
            ReturnPeriodId = returnPeriodId,
            Row = row,
            Basis = basis,
            TaxableValue = amounts.TaxableValue == 0 ? null : amounts.TaxableValue,
            Igst = amounts.Igst,
            Cgst = amounts.Cgst,
            Sgst = amounts.Sgst,
            Cess = amounts.Cess,
            Reason = trimmed,
            CreatedBy = actor,
            CreatedAt = now,
            ReversesAdjustmentId = reverses,
        };
    }

    private static bool Valid(decimal amount) => amount is >= 0 and <= MaxAmount && decimal.Round(amount, 2) == amount;
}
