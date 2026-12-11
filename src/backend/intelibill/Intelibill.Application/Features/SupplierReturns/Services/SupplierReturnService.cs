using Intelibill.Domain.Events;
using Wolverine;
using ErrorOr;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.SupplierReturns.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.SupplierReturns.Services;

/// <summary>Coordinates immutable commercial facts inside the financial operation transaction.</summary>
public sealed class SupplierReturnService(
    SupplierReturnAccess access,
    IPurchaseReceiptValueRepository receipts,
    ISupplierReturnRepository returns,
    ISupplierReturnMutationLock locks,
    IPostingPeriodPolicy periods,
    IBusinessClock clock,
    IFinancialOperationExecutor executor,
    IShopLicenceFence licence,
    IUnitOfWork uow,
    IMessageBus messageBus,
    SupplierReturnCreditPoster creditPoster,
    SupplierReturnShipper shipper,
    PurchaseReceiptDetailReader detailReader)
{
    private static readonly SupplierReturnRequestValidator ShipmentValidator = new();
    private static readonly SupplierReturnCreditRequestValidator CreditValidator = new();
    private static Error Invalid(string code, string message) => Error.Validation($"SupplierReturn.{code}", message);
    private static Error Conflict(string code, string message) => Error.Conflict($"SupplierReturn.{code}", message);
    private static Error Missing => Error.NotFound("PurchaseReceipt.NotFound", "Receipt lot was not found.");
    private static Error VersionConflict => Conflict("VersionConflict", "The receipt, stock or return changed. Refresh the preview.");

    private static ErrorOr<string> Validate(string? key, string? reason)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128)
        {
            return Error.Validation("Operation.InvalidKey", "Operation key must be 1 to 128 characters.");
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 3 or > 255)
        {
            return Invalid("ReasonInvalid", "Reason must be 3 to 255 characters.");
        }

        return key.Trim();
    }
    private async Task<ErrorOr<Success>> FenceAndLock(
        Shop shop, Guid supplierId, IReadOnlyCollection<Guid> ids, DateOnly date, CancellationToken ct)
    {
        var fence = await periods.AuthorizeForWriteAsync(shop.Id, date, ct);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var outcome = await locks.LockAsync(shop.Id, supplierId, ids, ct);
        if (outcome != RowLockOutcome.Acquired)
        {
            return Conflict("Busy", "Supplier receipts are busy or unavailable. Retry this operation.");
        }

        return Result.Success;
    }
    public async Task<ErrorOr<SupplierReturnDetailDto>> RecordAsync(
        Guid actor,
        Guid shopId,
        SupplierReturnRequest request,
        CancellationToken ct)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, request.CreditAccepted, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        var valid = Validate(request.OperationKey, request.Reason);
        if (valid.IsError)
        {
            return valid.Errors;
        }

        var shape = ValidateShipmentShape(request);
        if (shape.IsError)
        {
            return shape.Errors;
        }

        var canonical = CanonicalShipment(request);
        var outcome = await executor.ExecuteAsync<SupplierReturnDetailDto>(
            new(shopId, FinancialOperationType.SupplierReturn, valid.Value) { SuspensionAction = LicenceAction.SourceCorrection },
            actor,
            request.SupplierId,
            FinancialOperationHasher.Compute(canonical),
            async token =>
            {
                var lease = await licence.EnterAsync(shopId, LicenceAction.SourceCorrection, token);
                if (lease.IsError)
                {
                    return lease.Errors;
                }

                var now = clock.UtcNow;
                var date = clock.GetBusinessDate(now, auth.Value.BusinessTimeZoneId);
                var locked = await FenceAndLock(
                    auth.Value, request.SupplierId, request.Lines.Select(line => line.ReceiptValueId).ToArray(), date, token);
                if (locked.IsError)
                {
                    return locked.Errors;
                }

                if (lease.Value.CurrentDecision().EnforcedDenial() is { } lockDenial)
                {
                    return lockDenial;
                }

                var supplier = await shipper.LoadSourceSupplierAsync(shopId, request.SupplierId, token);
                if (supplier.IsError)
                {
                    return supplier.Errors;
                }

                var rows = await returns.GetReceiptsAsync(shopId, request.Lines.Select(x => x.ReceiptValueId).ToArray(), token);
                if (rows.Count != request.Lines.Count)
                {
                    return Missing;
                }

                var document = StartShipment(actor, shopId, request, auth.Value, supplier.Value, now, date);
                var shipped = await shipper.ShipLotsAsync(actor, auth.Value, request, supplier.Value, rows, document, now, token);
                if (shipped.IsError)
                {
                    return shipped.Errors;
                }

                await returns.AddAsync(document, token);
                if (request.CreditAccepted)
                {
                    var accepted = await AcceptProposedCreditAsync(actor, request, auth.Value, rows, document, now, date, token);
                    if (accepted.IsError)
                    {
                        return accepted.Errors;
                    }
                }
                if (
                    SupplierReturnPolicy.CheckCompletion(
                        lease.Value,
                        rows,
                        request.SupplierId,
                        clock,
                        document.ShippedAt,
                        document) is { } denied)
                {
                    return denied;
                }

                try
                { await uow.SaveChangesAsync(token); }
                catch (Exception ex) when (uow.IsConcurrencyConflict(ex)) { return VersionConflict; }
                return Map(document, rows);
            }, ct);
        if (!outcome.IsError)
        {
            await messageBus.PublishAsync(
                new InventoryStockChangedDomainEvent(shopId, outcome.Value.Lines.Select(line => line.ItemId).Distinct().ToArray()));
        }
        return outcome;
    }
    private static ErrorOr<Success> ValidateShipmentShape(SupplierReturnRequest request)
    {
        var validation = ShipmentValidator.Validate(request);
        if (!validation.IsValid)
        {
            return validation.Errors.Select(x => Error.Validation("SupplierReturn.InvalidRequest", x.ErrorMessage)).ToList();
        }

        if (request.Lines is null
            || request.Lines.Count is < 1 or > 100
            || request.Lines.Select(x => x.ReceiptValueId).Distinct().Count() != request.Lines.Count)
        {
            return Invalid("LinesInvalid", "Select 1 to 100 distinct receipt lots.");
        }

        if (request.SupplierReference?.Length > 255)
        {
            return Invalid("ReferenceInvalid", "Supplier reference cannot exceed 255 characters.");
        }

        return Result.Success;
    }
    private static SupplierReturnRequest CanonicalShipment(SupplierReturnRequest request) => request with
    {
        OperationKey = "",
        Reason = request.Reason.Trim(),
        SupplierReference = request.SupplierReference?.Trim(),
        Lines = request.Lines
            .OrderBy(x => x.ReceiptValueId)
            .Select(
                x => x with
                {
                    Quantity = FinancialOperationHasher.NormalizeAmount(x.Quantity),
                    ProposedCreditAmount = FinancialOperationHasher.NormalizeAmount(x.ProposedCreditAmount)
                })
            .ToArray()
    };
    private static SupplierReturn StartShipment(
        Guid actor,
        Guid shopId,
        SupplierReturnRequest request,
        Shop shop,
        Supplier supplier,
        DateTimeOffset now,
        DateOnly date) =>
        SupplierReturn.Create(
            shopId,
            request.SupplierId,
            $"SR-{Guid.NewGuid():N}",
            request.Reason,
            actor,
            now,
            date,
            shop.BusinessTimeZoneId,
            shop.Name,
            supplier.Name).Value;

    private Task<ErrorOr<PostedCreditNotes>> AcceptProposedCreditAsync(
        Guid actor,
        SupplierReturnRequest request,
        Shop shop,
        IReadOnlyList<PurchaseReceiptValue> rows,
        SupplierReturn document,
        DateTimeOffset now,
        DateOnly date,
        CancellationToken token) =>
        creditPoster.PostAsync(
            document,
            document.Lines.Select(x => new SupplierReturnCreditLineInput(x.Id, x.ProposedCreditAmount)).ToArray(),
            actor,
            request.Reason,
            request.SupplierReference,
            shop,
            rows,
            [],
            InwardGstReporting.Natural(date),
            now,
            date,
            token);
    public async Task<ErrorOr<SupplierReturnDetailDto>> AcceptAsync(
        Guid actor,
        Guid shopId,
        Guid id,
        SupplierReturnCreditRequest request,
        CancellationToken ct)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, true, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        var valid = Validate(request.OperationKey, request.Reason);
        if (valid.IsError)
        {
            return valid.Errors;
        }

        var validation = CreditValidator.Validate(request);
        if (!validation.IsValid)
        {
            return validation.Errors.Select(x => Error.Validation("SupplierReturn.InvalidRequest", x.ErrorMessage)).ToList();
        }

        if (request.Lines is null || request.Lines.Count is < 1 or > 100)
        {
            return Invalid("LinesInvalid", "Every return line requires an agreed amount.");
        }

        if (request.CreditNote is not null && request.CreditNotes is { Count: > 0 })
        {
            return Errors.SupplierReturn.CreditNoteLinesInvalid;
        }

        IReadOnlyList<SupplierReturnCreditNoteInput> notes = request.CreditNote is { } single
            ? [single]
            : request.CreditNotes ?? [];
        if (notes.Count > request.Lines.Count || notes.Any(note => note?.Lines is null || note.Lines.Any(line => line is null))
            || notes.Select(note => note.OriginalBillId).Distinct().Count() != notes.Count)
        {
            return Errors.SupplierReturn.CreditNoteLinesInvalid;
        }

        var canonical = request with
        {
            OperationKey = "",
            Reason = request.Reason.Trim(),
            SupplierReference = request.SupplierReference?.Trim(),
            Lines = request.Lines
                .OrderBy(x => x.ReturnLineId)
                .Select(x => x with { AcceptedAmount = FinancialOperationHasher.NormalizeAmount(x.AcceptedAmount) })
                .ToArray()
        };
        var hash = SupplierReturnCreditIntentHash.Compute(id, canonical, notes);
        return await executor.ExecuteAsync<SupplierReturnDetailDto>(
            new(shopId, FinancialOperationType.SupplierReturnCredit, valid.Value) { SuspensionAction = LicenceAction.SourceCorrection },
            actor,
            id,
            hash,
            async token =>
            {
                var lease = await licence.EnterAsync(shopId, LicenceAction.SourceCorrection, token);
                if (lease.IsError)
                {
                    return lease.Errors;
                }

                if (lease.Value.CurrentDecision().EnforcedDenial() is { } admissionDenial)
                {
                    return admissionDenial;
                }

                var source = await returns.GetDetailAsync(shopId, id, token);
                if (lease.Value.CurrentDecision().EnforcedDenial() is { } sourceDenial)
                {
                    return sourceDenial;
                }

                if (source is null)
                {
                    return Errors.SupplierReturn.NotFound;
                }

                var ids = source.Lines.Select(x => x.ReceiptValueId).ToArray();
                var now = clock.UtcNow;
                var date = clock.GetBusinessDate(now, auth.Value.BusinessTimeZoneId);
                var periodsLease = notes.Count == 0
                    ? await periods.AuthorizeForWriteAsync(shopId, date, token)
                    : await periods.AuthorizeForInwardWriteAsync(
                        shopId, await creditPoster.PrepareInwardPostingAsync(shopId, date, notes, token), token);
                if (periodsLease.IsError)
                {
                    return periodsLease.Errors;
                }

                if (await locks.LockAsync(shopId, source.SupplierId, ids, token) != RowLockOutcome.Acquired)
                {
                    return Conflict("Busy", "Supplier receipts are busy or unavailable. Retry this operation.");
                }

                if (await locks.LockReturnAsync(shopId, id, token) != RowLockOutcome.Acquired)
                {
                    return Conflict("Busy", "Supplier return is busy. Retry this operation.");
                }

                if (lease.Value.CurrentDecision().EnforcedDenial() is { } lockDenial)
                {
                    return lockDenial;
                }

                var document = await returns.GetDetailAsync(shopId, id, token);
                if (document is null)
                {
                    return Missing;
                }

                if (document.Version != request.ExpectedVersion || request.ExpectedVersion == 0)
                {
                    return VersionConflict;
                }

                var rows = await returns.GetReceiptsAsync(shopId, ids, token);
                if (rows.Count != ids.Distinct().Count())
                {
                    return Missing;
                }

                var posted = await creditPoster.PostAsync(
                    document,
                    request.Lines,
                    actor,
                    request.Reason,
                    request.SupplierReference,
                    auth.Value,
                    rows,
                    notes,
                    periodsLease.Value.Inward,
                    now,
                    date,
                    token);
                if (posted.IsError)
                {
                    return posted.Errors;
                }

                returns.Update(document);
                foreach (var receipt in rows)
                {
                    receipts.Update(receipt);
                }

                if (
                    SupplierReturnPolicy.CheckCompletion(
                        lease.Value,
                        rows,
                        document.SupplierId,
                        clock,
                        document.ShippedAt,
                        document) is { } denied)
                {
                    return denied;
                }

                try
                {
                    await uow.SaveChangesAsync(token);
                }
                catch (Exception ex) when (uow.IsConcurrencyConflict(ex))
                {
                    return VersionConflict;
                }
                catch (Exception ex) when (uow.IsUniqueViolation(ex, Domain.Common.SupplierBillConstraints.DocumentUnique))
                {
                    return Errors.SupplierBill.DuplicateDocument;
                }
                return Map(document, rows, posted.Value.Notes);
            }, ct);
    }
    private static SupplierReturnDetailDto Map(
        SupplierReturn document, IReadOnlyList<PurchaseReceiptValue> rows, IReadOnlyList<SupplierReturnCreditNoteDto>? notes = null) =>
        PurchaseReceiptDetailReader.Map(document, rows.ToDictionary(row => row.Id, row => row.SupplierBillId), notes);
    public async Task<ErrorOr<SupplierReturnDetailDto>> GetAsync(Guid actor, Guid shopId, Guid id, CancellationToken ct)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, false, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        var document = await returns.GetDetailAsync(shopId, id, ct);
        return document is null ? Errors.SupplierReturn.NotFound : await detailReader.ReadReturnAsync(document, ct);
    }
    public async Task<ErrorOr<Intelibill.Domain.ValueObjects.IssuedPurchaseDebitNoteSnapshot>> GetDebitNoteAsync(
        Guid actor, Guid shopId, Guid id, CancellationToken ct)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, false, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        var document = await returns.GetDetailAsync(shopId, id, ct);
        return document?.DebitNoteDocument is { } note ? note : Errors.SupplierReturn.DebitNoteNotFound;
    }

    public async Task<ErrorOr<PurchaseReceiptDetailDto>> GetReceiptAsync(Guid actor, Guid shopId, Guid id, CancellationToken ct)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, false, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        var receipt = await receipts.GetByIdAsync(id, ct);
        if (receipt is null || receipt.ShopId != shopId)
        {
            return Missing;
        }

        return await detailReader.ReceiptDetail(receipt, ct);
    }
    public async Task<ErrorOr<SupplierReturnPreviewDto>> PreviewAsync(
        Guid actor,
        Guid shopId,
        SupplierReturnPreviewRequest request,
        CancellationToken ct)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, false, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        if (request.Lines is null
            || request.Lines.Count is < 1 or > 100
            || request.Lines.Select(x => x.ReceiptValueId).Distinct().Count() != request.Lines.Count)
        {
            return Invalid("LinesInvalid", "Select distinct receipt lots.");
        }

        var result = new List<PurchaseReceiptDetailDto>();
        foreach (var input in request.Lines)
        {
            var receipt = await receipts.GetByIdAsync(input.ReceiptValueId, ct);
            if (receipt is null || receipt.ShopId != shopId || receipt.SupplierId != request.SupplierId)
            {
                return Missing;
            }

            var detail = await detailReader.ReceiptDetail(receipt, ct);
            result.Add(
                detail with
                {
                    SuggestedCreditAmount = Math.Min(
                        Math.Max(0m, receipt.EffectiveTotalCost - detail.ReturnCreditAmount),
                        decimal.Round(
                            receipt.EffectiveTotalCost * Math.Max(0, input.Quantity) / receipt.ReceivedQuantity,
                            2,
                            MidpointRounding.AwayFromZero))
                });
        }
        return new SupplierReturnPreviewDto(result);
    }
}
