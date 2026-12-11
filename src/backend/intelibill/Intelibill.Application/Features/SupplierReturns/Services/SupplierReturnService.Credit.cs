using ErrorOr;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.SupplierReturns.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.SupplierReturns.Services;

public sealed partial class SupplierReturnService
{
#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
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
            token => LockAndAcceptCreditAsync(
                new CreditRequest(actor, shopId, id, auth.Value, request, notes), token),
            ct);
    }
#pragma warning restore CA1062

    private sealed record CreditRequest(
        Guid Actor,
        Guid ShopId,
        Guid ReturnId,
        Shop Shop,
        SupplierReturnCreditRequest Request,
        IReadOnlyList<SupplierReturnCreditNoteInput> Notes);

    private sealed record CreditLocks(
        Guid[] ReceiptIds,
        DateTimeOffset Now,
        DateOnly Date,
        PostingPeriodLease Period);

    private async Task<ErrorOr<SupplierReturnDetailDto>> LockAndAcceptCreditAsync(
        CreditRequest credit,
        CancellationToken token)
    {
        var shopId = credit.ShopId;
        var lease = await licence.EnterAsync(shopId, LicenceAction.SourceCorrection, token);
        if (lease.IsError)
        {
            return lease.Errors;
        }

        if (lease.Value.CurrentDecision().EnforcedDenial() is { } admissionDenial)
        {
            return admissionDenial;
        }

        var locked = await LockPeriodReceiptsAndReturnAsync(credit, lease.Value, token);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var staged = await StageLockedCreditAsync(credit, locked.Value, lease.Value, token);
        if (staged.IsError)
        {
            return staged.Errors;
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
        var (document, rows, posted) = staged.Value;
        return Map(document, rows, posted.Notes);
    }

    private async Task<ErrorOr<CreditLocks>> LockPeriodReceiptsAndReturnAsync(
        CreditRequest credit,
        ShopLicenceLease lease,
        CancellationToken token)
    {
        var (_, shopId, id, shop, _, notes) = credit;
        var source = await returns.GetDetailAsync(shopId, id, token);
        if (lease.CurrentDecision().EnforcedDenial() is { } sourceDenial)
        {
            return sourceDenial;
        }

        if (source is null)
        {
            return Errors.SupplierReturn.NotFound;
        }

        var ids = source.Lines.Select(x => x.ReceiptValueId).ToArray();
        var now = clock.UtcNow;
        var date = clock.GetBusinessDate(now, shop.BusinessTimeZoneId);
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

        if (lease.CurrentDecision().EnforcedDenial() is { } lockDenial)
        {
            return lockDenial;
        }

        return new CreditLocks(ids, now, date, periodsLease.Value);
    }

    private async Task<ErrorOr<(SupplierReturn Document, IReadOnlyList<PurchaseReceiptValue> Rows)>> LoadLockedCreditAsync(
        CreditRequest credit,
        Guid[] ids,
        CancellationToken token)
    {
        var (_, shopId, id, _, request, _) = credit;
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

        return (document, rows);
    }

    private sealed record StagedCredit(
        SupplierReturn Document,
        IReadOnlyList<PurchaseReceiptValue> Rows,
        PostedCreditNotes Posted);

    private async Task<ErrorOr<StagedCredit>> StageLockedCreditAsync(
        CreditRequest credit,
        CreditLocks locked,
        ShopLicenceLease lease,
        CancellationToken token)
    {
        var (actor, _, _, shop, request, notes) = credit;
        var (ids, now, date, periodsLease) = locked;
        var loaded = await LoadLockedCreditAsync(credit, ids, token);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var (document, rows) = loaded.Value;
        var posted = await creditPoster.PostAsync(
            document,
            new ReturnCreditTerms(actor, request.Reason, request.SupplierReference, request.Lines, notes),
            new ReturnCreditSource(shop, rows),
            new ReturnCreditDate(periodsLease.Inward, now, date),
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

        if (SupplierReturnPolicy.CheckCompletion(
                lease,
                rows,
                document.SupplierId,
                clock,
                document.ShippedAt,
                document) is { } denied)
        {
            return denied;
        }

        return new StagedCredit(document, rows, posted.Value);
    }
}
