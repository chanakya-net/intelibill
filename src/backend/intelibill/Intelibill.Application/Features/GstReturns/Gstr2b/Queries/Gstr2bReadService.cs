using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Matching;
using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Queries;

public sealed class Gstr2bReadService(Gstr2bAccess access, IGstReturnPeriodRepository returns, IGstr2bRepository repository)
{
    private const int MaxChoiceCount = 100;
    private const int MaxCaseEvents = 500;

    public async Task<ErrorOr<Gstr2bReport>> ReadAuthorizedReportAsync(
        Guid shopId,
        Guid actorUserId,
        GstReturnMonth period,
        CancellationToken ct)
    {
        var shop = await AuthorizeAsync(shopId, actorUserId, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        return await ReadReportAsync(shop.Value, period, ct);
    }

    internal async Task<ErrorOr<Gstr2bShop>> AuthorizeAsync(Guid shop, Guid actor, CancellationToken ct)
    {
        if (await access.CheckActorAsync(shop, actor, null, ct) is { } denied)
        {
            return denied;
        }

        return await access.ReadShopAsync(shop, ct);
    }

    internal async Task<bool> IsFiledAsync(Gstr2bShop shop, GstReturnMonth period, CancellationToken ct)
    {
        if (!period.IsValidGstPeriod || period.Year >= 9999)
        {
            return false;
        }

        var key = await access.FilingKeyAsync(shop, period, ct);
        var result = await returns.GetAsync(shop.ShopId, shop.Gstin, GstReturnType.Gstr3b, key.PeriodStart, ct);
        return result?.Status == GstReturnStatus.Filed;
    }

    internal async Task<Gstr2bMatchDto[]> ReadMatchesAsync(
        Gstr2bPeriodKey period,
        Guid import,
        IReadOnlyList<Gstr2bMatch> matches,
        CancellationToken ct)
    {
        if (matches.Count == 0)
        {
            return [];
        }

        var lineIds = matches.Select(match => match.Gstr2bLineId).OfType<Guid>().Distinct().ToArray();
        var billIds = matches.Select(match => match.SupplierBillId).OfType<Guid>().Distinct().ToArray();
        var keys = matches.Select(match => match.MatchKey).Distinct(StringComparer.Ordinal).ToArray();
        var cases = new Gstr2bCaseDecisions(await repository.ListCasesForReviewAsync(period, new(keys, lineIds, billIds), ct));
        var lines = (await repository.ListLinesByIdsAsync(period, import, lineIds, ct)).ToDictionary(line => line.Id);
        var books = (await repository.ListBooksByIdsAsync(period, billIds, ct)).ToDictionary(book => book.SupplierBillId);
        return matches.Select(match => ToMatch(
            match,
            match.Gstr2bLineId is { } line ? lines.GetValueOrDefault(line) : null,
            match.SupplierBillId is { } bill ? books.GetValueOrDefault(bill) : null,
            cases.For(match))).ToArray();
    }

    internal async Task<ErrorOr<Gstr2bReport>> ReadReportAsync(
        Gstr2bShop shop, GstReturnMonth month, CancellationToken ct)
    {
        var key = shop.Period(month);
        var imported = await repository.GetCurrentAsync(key, ct);
        var filed = await IsFiledAsync(shop, month, ct);
        if (imported is null)
        {
            return new Gstr2bReport(Summarize(shop, month, null, new MatchingData([], [], []), false, filed), [], [], []);
        }

        var matches = await repository.ListMatchesAsync(key, imported.Id, null, null, 0, Gstr2bPeriodSynchronizer.MaxMatches, ct);
        var cases = await repository.ListCasesAsync(key, null, null, null, 0, Gstr2bPeriodSynchronizer.MaxMatches, ct);
        if (matches.Total > matches.Items.Count || cases.Total > cases.Items.Count)
        {
            return Errors.Gstr2b.BooksLimitExceeded;
        }

        var rows = await ReadMatchesAsync(key, imported.Id, matches.Items, ct);
        var allLines = await repository.ListLinesAsync(key, imported.Id, ct);
        var matchedIds = matches.Items.Select(match => match.Gstr2bLineId).OfType<Guid>().ToHashSet();
        var archive = allLines.Where(line => !matchedIds.Contains(line.Id)).Select(Gstr2bDocumentDto.From).ToArray();
        var changed = await repository.HasBookChangesAsync(key, imported.LastMatchedAt, ct);
        return new Gstr2bReport(
            Summarize(shop, month, imported, new MatchingData(rows, allLines, cases.Items), changed, filed),
            rows, cases.Items.Select(Gstr2bCaseDto.From).ToArray(), archive);
    }

    internal async Task<Gstr2bCaseDto> ReadCaseAsync(
        Gstr2bShop shop, Gstr2bMatchCase item, Gstr2bImportHeader import, CancellationToken ct)
    {
        var key = item.Key;
        var portalId = item.LinkedGstr2bLineId ?? item.Gstr2bLineId;
        var bookId = item.LinkedSupplierBillId ?? item.SupplierBillId;
        var lines = await repository.ListLinesByIdsAsync(key, import.Id, portalId is { } line ? [line] : [], ct);
        var books = await repository.ListBooksByIdsAsync(key, bookId is { } bill ? [bill] : [], ct);
        var portal = lines.SingleOrDefault();
        var book = books.SingleOrDefault();
        var matches = await repository.ListMatchesForSubjectsAsync(key, import.Id, portalId, bookId, ct);
        var match = matches.FirstOrDefault(row => row.Gstr2bLineId == portalId && row.SupplierBillId == bookId);
        var events = await repository.ListCaseEventsAsync(key, item.Id, MaxCaseEvents, ct);
        var filed = await IsFiledAsync(shop, item.ReturnPeriod, ct);
        var available = filed || !item.IsCurrent || item.Status != Gstr2bCaseStatus.Open
            ? []
            : Gstr2bCaseActionPolicy.AllowedActions(item.CurrentOutcome)
                .Where(action => action != Gstr2bCaseAction.FlagSupplier || !item.SupplierFlagged).ToArray();
        var choices = await ReadChoicesAsync(item, import.Id, portal, book, ct);
        return Gstr2bCaseDto.From(item) with
        {
            Portal = portal is null ? null : Gstr2bDocumentDto.From(portal),
            Books = book is null ? null : Gstr2bDocumentDto.From(book),
            Differences = match?.Differences ?? Gstr2bDifference.None,
            Deltas = match is null ? null : Gstr2bMoneyDto.From(match.Deltas, DocumentDifference(portal, book)),
            AvailableActions = available,
            Events = events.Select(Gstr2bCaseEventDto.From).ToArray(),
            PortalChoices = choices.Select(Gstr2bDocumentDto.From).ToArray(),
        };
    }

    private async Task<IReadOnlyList<Gstr2bLine>> ReadChoicesAsync(
        Gstr2bMatchCase item, Guid import, Gstr2bLine? portal, Gstr2bBookCandidate? book, CancellationToken ct)
    {
        if (!item.IsCurrent || item.Status != Gstr2bCaseStatus.Open)
        {
            return [];
        }

        if (item.CurrentOutcome == Gstr2bMatchOutcome.DuplicateIn2B)
        {
            return await repository.ListLinesByMatchKeyAsync(item.Key, import, item.MatchKey, MaxChoiceCount, ct);
        }

        if (item.CurrentOutcome == Gstr2bMatchOutcome.OnlyInBooks && book is not null)
        {
            return await repository.ListUnpairedLinesForSupplierAsync(
                item.Key, import, book.SupplierGstin, book.DocumentKind, MaxChoiceCount, ct);
        }

        return portal is null ? [] : [portal];
    }

    private static Gstr2bMatchDto ToMatch(Gstr2bMatch match, Gstr2bLine? portal, Gstr2bBookCandidate? book, Gstr2bMatchCase? item)
    {
        var resolution = item?.Resolution;
        if (!match.IsUserConfirmed && resolution is Gstr2bCaseAction.LinkToBill or Gstr2bCaseAction.BookNewBill)
        {
            resolution = null;
        }

        var outcome = portal is not null && book is not null && portal.SupplierGstin != book.SupplierGstin
            ? Gstr2bMatchOutcome.GstinMismatch
            : match.Outcome;
        var portalContext = portal is null
            ? (Gstr2bPortalAdviceContext?)null
            : new Gstr2bPortalAdviceContext(portal.ItcAvailability, portal.ReverseCharge);
        var advice = ImsAdviceRules.Advise(outcome, portalContext, resolution, item?.IneligibilityReason);
        return new Gstr2bMatchDto(match.Id, match.MatchKey, outcome, match.Gstr2bLineId, match.SupplierBillId,
            portal is null ? null : Gstr2bDocumentDto.From(portal), book is null ? null : Gstr2bDocumentDto.From(book),
            match.Differences, Gstr2bMoneyDto.From(match.Deltas, DocumentDifference(portal, book)), match.IsUserConfirmed,
            advice.Advice, advice.ReasonKey);
    }

    private static decimal DocumentDifference(Gstr2bLine? portal, Gstr2bBookCandidate? book) =>
        portal is not null && book is not null ? book.DocumentValue - portal.DocumentValue : 0m;

    private readonly record struct MatchingData(
        Gstr2bMatchDto[] Rows,
        IReadOnlyList<Gstr2bLine> Portal,
        IReadOnlyList<Gstr2bMatchCase> Cases);

    private static Gstr2bSummaryDto Summarize(
        Gstr2bShop shop,
        GstReturnMonth month,
        Gstr2bImportHeader? imported,
        MatchingData matchingData,
        bool changed,
        bool filed)
    {
        var (rows, portal, cases) = matchingData;

        var counts = rows.ToLookup(row => row.Outcome);
        var advice = rows.ToLookup(row => row.ImsAdvice);
        var portalTotal = imported?.Totals ?? default;
        var documentTotal = portal.Sum(line => Sign(line.DocumentKind) * line.DocumentValue);
        return new Gstr2bSummaryDto(
            month.ToString(),
            shop.Gstin,
            imported is null ? null : Gstr2bImportDto.From(imported, month),
            Enum.GetValues<Gstr2bMatchOutcome>().ToDictionary(outcome => outcome, outcome => counts[outcome].Count()),
            Gstr2bMoneyDto.From(portalTotal, documentTotal),
            TotalBooks(rows.Select(row => row.Books).OfType<Gstr2bDocumentDto>()),
            cases.Count(item => item.IsCurrent && item.Status == Gstr2bCaseStatus.Open),
            changed,
            Enum.GetValues<ImsAdvice>().ToDictionary(result => result, result => advice[result].Count()),
            filed);
    }

    private static Gstr2bMoneyDto TotalBooks(IEnumerable<Gstr2bDocumentDto> books)
    {
        var totals = books.Aggregate(new decimal[6], (total, book) =>
        {
            var sign = Sign(book.Kind);
            var amount = book.Amounts;
            total[0] += sign * amount.Taxable;
            total[1] += sign * amount.Igst;
            total[2] += sign * amount.Cgst;
            total[3] += sign * amount.Sgst;
            total[4] += sign * amount.Cess;
            total[5] += sign * amount.DocumentValue;
            return total;
        });
        return new Gstr2bMoneyDto(totals[0], totals[1], totals[2], totals[3], totals[4], totals[5]);
    }

    private static int Sign(Gstr2bDocumentKind kind) => kind == Gstr2bDocumentKind.CreditNote ? -1 : 1;
}

public sealed record Gstr2bReport(
    Gstr2bSummaryDto Summary, Gstr2bMatchDto[] Matches, Gstr2bCaseDto[] Cases, Gstr2bDocumentDto[] ArchivedDocuments);
