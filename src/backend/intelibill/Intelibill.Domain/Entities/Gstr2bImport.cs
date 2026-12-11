using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Gstr2bImport : BaseEntity
{
    private Gstr2bImport() { }

    public Guid ShopId { get; private set; }
    public string RecipientGstin { get; private set; } = string.Empty;
    public int ReturnPeriodValue { get; private set; }
    public GstReturnMonth ReturnPeriod => new(ReturnPeriodValue);
    public int ImportVersion { get; private set; }
    public bool IsCurrent { get; private set; }
    public Gstr2bSourceFormat SourceFormat { get; private set; }
    public string? SchemaVersion { get; private set; }
    public DateOnly? GeneratedOn { get; private set; }
    public string ContentSha256 { get; private set; } = string.Empty;
    public string RawDocument { get; private set; } = string.Empty;
    public int DocumentCount { get; private set; }
    public decimal TotalTaxable { get; private set; }
    public decimal TotalIgst { get; private set; }
    public decimal TotalCgst { get; private set; }
    public decimal TotalSgst { get; private set; }
    public decimal TotalCess { get; private set; }
    public Guid ImportedBy { get; private set; }
    public DateTimeOffset ImportedAt { get; private set; }
    public DateTimeOffset LastMatchedAt { get; private set; }
    public DateTimeOffset? SupersededAt { get; private set; }

    public Gstr2bPeriodKey Key => new(ShopId, RecipientGstin, ReturnPeriod);
    public Gstr2bAmounts Totals => new(TotalTaxable, TotalIgst, TotalCgst, TotalSgst, TotalCess);

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on key would change exception behavior.
    public static Gstr2bImport Create(
        Gstr2bPeriodKey key,
        int version,
        Gstr2bSourceFormat sourceFormat,
        string? schemaVersion,
        DateOnly? generatedOn,
        string contentSha256,
        string rawDocument,
        int documentCount,
        Gstr2bAmounts totals,
        Guid importedBy,
        DateTimeOffset importedAt)
    {
        var import = new Gstr2bImport
        {
            ShopId = key.ShopId,
            RecipientGstin = key.RecipientGstin,
            ReturnPeriodValue = key.ReturnPeriod.Value,
            ImportVersion = version,
            IsCurrent = true,
            SourceFormat = sourceFormat,
            SchemaVersion = schemaVersion,
            GeneratedOn = generatedOn,
            ContentSha256 = contentSha256,
            RawDocument = rawDocument,
            DocumentCount = documentCount,
            TotalTaxable = totals.TaxableValue,
            TotalIgst = totals.Igst,
            TotalCgst = totals.Cgst,
            TotalSgst = totals.Sgst,
            TotalCess = totals.Cess,
            ImportedBy = importedBy,
            ImportedAt = importedAt,
            LastMatchedAt = importedAt,
            CreatedAt = importedAt,
        };
        import.AddDomainEvent(new Gstr2bStatementImportedDomainEvent(
            import.ShopId,
            import.Id,
            import.RecipientGstin,
            import.ReturnPeriodValue,
            import.ImportVersion,
            import.SourceFormat,
            import.DocumentCount,
            import.TotalTaxable,
            import.TotalIgst,
            import.TotalCgst,
            import.TotalSgst,
            import.TotalCess,
            import.ContentSha256));
        return import;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

    public void MarkMatched(DateTimeOffset at) => LastMatchedAt = at;

    public void RecordManualRematch(DateTimeOffset at)
    {
        LastMatchedAt = at;
        AddDomainEvent(new Gstr2bStatementRematchedDomainEvent(
            ShopId,
            Id,
            RecipientGstin,
            ReturnPeriodValue,
            ImportVersion,
            DocumentCount));
    }

    public void Supersede(DateTimeOffset at)
    {
        if (!IsCurrent)
        {
            return;
        }

        IsCurrent = false;
        SupersededAt = at;
    }
}
