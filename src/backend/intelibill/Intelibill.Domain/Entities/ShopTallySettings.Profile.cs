namespace Intelibill.Domain.Entities;

public sealed partial class ShopTallySettings
{
    public string InvoiceMode { get; private set; } = "AccountsOnly";
    public string WalkInHandling { get; private set; } = "CashLedger";
    public string SalesLedgerMode { get; private set; } = "Single";
    public string DefaultGodownName { get; private set; } = "Main Location";
    public long ExportRevision { get; private set; }
    public string VoucherTypesJson { get; private set; } = "{}";

#pragma warning disable CA1062 // An explicit null guard on values would change exception behavior.
    public bool ChangeExportProfile(ShopTallyProfileValues values, Guid actor, DateTimeOffset now)
    {
        if (CompanyName == values.CompanyName
            && InvoiceMode == values.InvoiceMode
            && WalkInHandling == values.WalkInHandling
            && SalesLedgerMode == values.SalesLedgerMode
            && DefaultGodownName == values.DefaultGodownName
            && VoucherTypesJson == values.VoucherTypesJson)
        {
            return false;
        }

        CompanyName = values.CompanyName;
        InvoiceMode = values.InvoiceMode;
        WalkInHandling = values.WalkInHandling;
        SalesLedgerMode = values.SalesLedgerMode;
        DefaultGodownName = values.DefaultGodownName;
        VoucherTypesJson = values.VoucherTypesJson;
        MarkUpdated(actor, now);
        return true;
    }
#pragma warning restore CA1062

    public void RecordExport() => ExportRevision = checked(ExportRevision + 1);

    public void MarkUpdated(Guid actor, DateTimeOffset now)
    {
        Version = checked(Version + 1);
        UpdatedAt = now;
        UpdatedByUserId = actor;
    }
}

public sealed record ShopTallyProfileValues(
    string CompanyName,
    string InvoiceMode,
    string WalkInHandling,
    string SalesLedgerMode,
    string DefaultGodownName,
    string VoucherTypesJson);
