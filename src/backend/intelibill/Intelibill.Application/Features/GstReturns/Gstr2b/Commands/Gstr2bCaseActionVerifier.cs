using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.GstReturns.Gstr2b.Matching;
using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using CaseErrors = Intelibill.Domain.Common.Errors.Gstr2bCase;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Commands;

public sealed class Gstr2bCaseActionVerifier(IGstr2bRepository repository)
{
    internal async Task<ErrorOr<Success>> ApplyAsync(
        TakeGstr2bCaseActionCommand command, Gstr2bImport import, Gstr2bMatchCase item, DateTimeOffset now, CancellationToken ct)
    {
        if (!item.IsCurrent)
        {
            return CaseErrors.ActionNotAllowed;
        }

        if (item.Status != Gstr2bCaseStatus.Open)
        {
            return CaseErrors.CaseAlreadyResolved;
        }

        if (!Gstr2bCaseActionPolicy.IsAllowed(item.CurrentOutcome, command.Action))
        {
            return CaseErrors.ActionNotAllowed;
        }

        var (action, actor, reason) = (command.Action, command.Actor.UserId, command.Reason ?? string.Empty);
        return action switch
        {
            Gstr2bCaseAction.LinkToBill or Gstr2bCaseAction.BookNewBill =>
                await ApplyLinkAsync(command, import, item, reason, now, ct),
            Gstr2bCaseAction.MarkIneligible when command.IneligibilityReason is { } why => item.MarkIneligible(why, reason, actor, now),
            Gstr2bCaseAction.MarkIneligible => CaseErrors.IneligibilityReasonRequired,
            Gstr2bCaseAction.Defer => item.Defer(GstReturnMonth.Of(item.ReturnPeriod.LastDay.AddDays(1)), reason, actor, now),
            Gstr2bCaseAction.FlagSupplier => item.FlagSupplier(reason, actor, now),
            _ => Errors.Gstr2b.UnknownAction,
        };
    }

    private async Task<ErrorOr<Success>> ApplyLinkAsync(
        TakeGstr2bCaseActionCommand command,
        Gstr2bImport import,
        Gstr2bMatchCase item,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var lineId = command.Gstr2bLineId ?? item.Gstr2bLineId;
        if (lineId is not { } selectedLine)
        {
            return Errors.Gstr2b.LineNotInCurrentImport;
        }

        var bookId = command.SupplierBillId ?? item.SupplierBillId;
        if (bookId is not { } selectedBook)
        {
            return Errors.Gstr2b.BillNotFound;
        }

        var lines = await repository.ListLinesByIdsAsync(item.Key, import.Id, [selectedLine], ct);
        var line = lines.SingleOrDefault();
        if (line?.MatchKey is null || !AllowsLine(item, line))
        {
            return Errors.Gstr2b.LineNotInCurrentImport;
        }

        var book = await repository.GetBookAsync(item.Key, selectedBook, ct);
        if (book is null)
        {
            return Errors.Gstr2b.BillNotFound;
        }

        if (book.DocumentKind != line.DocumentKind)
        {
            return Errors.Gstr2b.BillKindMismatch;
        }

        if (line.SupplierGstin != book.SupplierGstin && item.CurrentOutcome != Gstr2bMatchOutcome.GstinMismatch)
        {
            return Errors.Gstr2b.BillSupplierMismatch;
        }

        if (command.Action == Gstr2bCaseAction.BookNewBill && book.RecordedAt <= item.CreatedAt)
        {
            return Errors.Gstr2b.BillNotNew;
        }

        if (item.SupplierBillId is { } original && original != selectedBook)
        {
            return CaseErrors.ActionNotAllowed;
        }

        var matches = await repository.ListMatchesForSubjectsAsync(item.Key, import.Id, line.Id, book.SupplierBillId, ct);
        if (!matches.Any(match => match.Gstr2bLineId == line.Id))
        {
            return Errors.Gstr2b.LineNotInCurrentImport;
        }

        if (matches.Any(match => match.Gstr2bLineId.HasValue && match.SupplierBillId.HasValue
            && (match.Gstr2bLineId != line.Id || match.SupplierBillId != book.SupplierBillId)))
        {
            return Errors.Gstr2b.BillAlreadyPaired;
        }

        var keys = matches.Select(match => match.MatchKey).Distinct(StringComparer.Ordinal).ToArray();
        var subjects = new Gstr2bReviewSubjects(keys, [line.Id], [book.SupplierBillId]);
        var reviewed = await repository.ListCasesForReviewAsync(item.Key, subjects, ct);
        if (reviewed.Any(candidate => candidate.Resolution is Gstr2bCaseAction.MarkIneligible or Gstr2bCaseAction.Defer))
        {
            return Errors.Gstr2b.SubjectAlreadyReviewed;
        }

        var evidence = Gstr2bEvidence.Of(line);
        return command.Action == Gstr2bCaseAction.BookNewBill
            ? item.RecordBookedBill(line.Id, book.SupplierBillId, evidence, reason, command.Actor.UserId, now)
            : item.LinkToBill(line.Id, book.SupplierBillId, evidence, reason, command.Actor.UserId, now);
    }

    private static bool AllowsLine(Gstr2bMatchCase item, Gstr2bLine line) => item.CurrentOutcome switch
    {
        Gstr2bMatchOutcome.OnlyInBooks => item.SupplierGstin == line.SupplierGstin,
        Gstr2bMatchOutcome.DuplicateIn2B => item.MatchKey == line.MatchKey,
        _ => item.Gstr2bLineId == line.Id,
    };
}
