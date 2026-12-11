using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;

public static class Gstr2bStatementValidator
{
    public const int MaxDocuments = 20_000;
    private const int MaxErrorPositions = 20;
    private static readonly DateOnly FirstGstDay = new GstReturnMonth(GstReturnMonth.MinimumValue).FirstDay;

#pragma warning disable CA1062 // An explicit null guard on statement would change exception behavior.
    public static ErrorOr<Gstr2bStatement> Validate(Gstr2bStatement statement, string shopGstin, GstReturnMonth requested)
    {
        if (!Gstin.IsValid(statement.RecipientGstin)
            || !string.Equals(statement.RecipientGstin, Gstin.Normalize(shopGstin), StringComparison.Ordinal))
        {
            return Errors.Gstr2b.RecipientGstinMismatch;
        }

        if (!statement.ReturnPeriod.IsValidGstPeriod || statement.ReturnPeriod != requested)
        {
            return Errors.Gstr2b.StatementPeriodMismatch;
        }

        if (statement.SchemaVersion?.Length > 20)
        {
            return Errors.Gstr2b.StatementSchemaInvalid("version");
        }

        if (statement.Documents.Count > MaxDocuments)
        {
            return Errors.Gstr2b.DocumentLimitExceeded;
        }

        var invalid = statement.Documents.Select((document, index) => (Document: document, Position: index + 1))
            .Where(entry => !IsValidDocument(entry.Document))
            .Take(MaxErrorPositions)
            .Select(entry => entry.Position)
            .ToArray();

        return invalid.Length > 0 ? Errors.Gstr2b.InvalidStatementDocuments(invalid) : statement;
    }
#pragma warning restore CA1062

    private static bool IsValidDocument(Gstr2bDocumentData document) =>
        HasValidSupplier(document)
        && document.DocumentDate >= FirstGstDay
        && IsValidReference(document.DocumentNumber)
        && IsValidOriginalReference(document)
        && document.SupplierTradeName?.Length is null or <= 200
        && document.SupplierFilingPeriod?.Length is null or 6
        && (document.PlaceOfSupplyStateCode is null || GstStateCodes.IsKnown(document.PlaceOfSupplyStateCode))
        && document.ItcUnavailableReason?.Length is null or <= 100
        && document.SourceType?.Length is null or <= 40
        && document.Irn?.Length is null or <= 64
        && Gstr2bJsonFields.IsValidAmount(document.DocumentValue)
        && Gstr2bJsonAmounts.AreValid(document.Amounts);

    private static bool HasValidSupplier(Gstr2bDocumentData document) =>
        document.SupplierGstin is null ? document.Section is Gstr2bSection.Impg : Gstin.IsValid(document.SupplierGstin);

    private static bool IsValidReference(string value) =>
        value.Length <= SupplierDocumentNumber.MaxLength && SupplierDocumentNumber.Normalize(value).Length > 0;

    private static bool IsValidOriginalReference(Gstr2bDocumentData document) =>
        document.Section is Gstr2bSection.B2ba or Gstr2bSection.Cdnra or Gstr2bSection.Isda
            ? document.OriginalDocumentNumber is { } number
                && IsValidReference(number)
                && document.OriginalDocumentDate is { } date && date >= FirstGstDay
            : document.OriginalDocumentNumber is null && document.OriginalDocumentDate is null;
}
