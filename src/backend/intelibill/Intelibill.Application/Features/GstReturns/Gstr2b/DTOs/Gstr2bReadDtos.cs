using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;

public sealed record Gstr2bImportDto(
    Guid Id,
    int Version,
    string Period,
    int DocumentCount,
    DateOnly? GeneratedOn,
    string? SchemaVersion,
    DateTimeOffset ImportedAt,
    DateTimeOffset? LastMatchedAt,
    bool IsCurrent)
{
    internal static Gstr2bImportDto From(Gstr2bImport import) =>
        new(import.Id, import.ImportVersion, import.ReturnPeriod.ToString(), import.DocumentCount,
            import.GeneratedOn, import.SchemaVersion, import.ImportedAt, import.LastMatchedAt, import.IsCurrent);

    internal static Gstr2bImportDto From(Gstr2bImportHeader import, GstReturnMonth period) =>
        new(import.Id, import.ImportVersion, period.ToString(), import.DocumentCount,
            import.GeneratedOn, import.SchemaVersion, import.ImportedAt, import.LastMatchedAt, import.IsCurrent);
}

public sealed record Gstr2bMoneyDto(decimal Taxable, decimal Igst, decimal Cgst, decimal Sgst, decimal Cess, decimal DocumentValue)
{
    internal static Gstr2bMoneyDto From(Gstr2bAmounts amounts, decimal documentValue) =>
        new(amounts.TaxableValue, amounts.Igst, amounts.Cgst, amounts.Sgst, amounts.Cess, documentValue);
}

public sealed record Gstr2bDocumentDto(
    Guid Id,
    string DocumentNumber,
    DateOnly DocumentDate,
    string? SupplierGstin,
    string? SupplierName,
    Gstr2bDocumentKind Kind,
    Gstr2bSection? Section,
    string? PlaceOfSupplyStateCode,
    bool ReverseCharge,
    Gstr2bItcAvailability? ItcAvailability,
    Gstr2bMoneyDto Amounts)
{
    internal static Gstr2bDocumentDto From(Gstr2bLine line) =>
        new(line.Id, line.DocumentNumber, line.DocumentDate, line.SupplierGstin, line.SupplierTradeName, line.DocumentKind,
            line.Section, line.PlaceOfSupplyStateCode, line.ReverseCharge, line.ItcAvailability,
            Gstr2bMoneyDto.From(line.Amounts, line.DocumentValue));

    internal static Gstr2bDocumentDto From(Gstr2bBookCandidate book) =>
        new(book.SupplierBillId, book.DocumentNumber, book.DocumentDate, book.SupplierGstin, book.SupplierName, book.DocumentKind,
            null, book.PlaceOfSupplyStateCode, book.ReverseCharge, null, Gstr2bMoneyDto.From(book.Amounts, book.DocumentValue));
}

public sealed record Gstr2bSummaryDto(
    string Period,
    string RecipientGstin,
    Gstr2bImportDto? CurrentImport,
    IReadOnlyDictionary<Gstr2bMatchOutcome, int> Counts,
    Gstr2bMoneyDto PortalTotals,
    Gstr2bMoneyDto BookTotals,
    int OpenCaseCount,
    bool BooksChanged,
    IReadOnlyDictionary<ImsAdvice, int> ImsCounts,
    bool Filed);

public sealed record Gstr2bMatchDto(
    Guid Id,
    string MatchKey,
    Gstr2bMatchOutcome Outcome,
    Guid? LineId,
    Guid? SupplierBillId,
    Gstr2bDocumentDto? Portal,
    Gstr2bDocumentDto? Books,
    Gstr2bDifference Differences,
    Gstr2bMoneyDto Deltas,
    bool IsUserConfirmed,
    ImsAdvice ImsAdvice,
    string AdviceReason);

public sealed record Gstr2bPageDto<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record Gstr2bExportDto(byte[] Content, string ContentType, string FileName);
