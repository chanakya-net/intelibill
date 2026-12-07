using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;

public sealed record Gstr2bStatement(
    string RecipientGstin,
    GstReturnMonth ReturnPeriod,
    string? SchemaVersion,
    DateOnly? GeneratedOn,
    IReadOnlyList<Gstr2bDocumentData> Documents);
