namespace Intelibill.Application.Common.Audit;

public static partial class AuditActions
{
    public const string ExportJobRequested = "ExportJob.Requested";
    public const string ExportJobFileDownloaded = "ExportJob.FileDownloaded";
    public const string TallyExportFileDownloaded = "TallyExport.FileDownloaded";
    public const string SyncExportDownloaded = "SyncExport.Downloaded";
    public const string GstReturnFileDownloaded = "GstReturn.FileDownloaded";
    public const string Gstr2bSourceDownloaded = "Gstr2b.SourceDownloaded";
}
