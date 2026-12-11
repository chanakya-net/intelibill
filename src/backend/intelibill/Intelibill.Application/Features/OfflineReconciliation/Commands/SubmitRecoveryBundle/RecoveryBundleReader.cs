using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

namespace Intelibill.Application.Features.OfflineReconciliation.Commands.SubmitRecoveryBundle;

internal static class RecoveryBundleReader
{
    private static readonly JsonSerializerOptions InvoiceSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    internal static string ComputeChecksum(string invoicesJson) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invoicesJson)));

    internal static List<OfflineSaleSyncCommand>? ReadInvoices(string invoicesJson)
    {
        List<OfflineSaleSyncCommand?>? invoices;
        try
        {
            invoices = JsonSerializer.Deserialize<List<OfflineSaleSyncCommand?>>(invoicesJson, InvoiceSerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        if (invoices is null || invoices.Any(invoice => invoice is null || (invoice.Items?.Any(line => line is null) ?? false)))
        {
            return null;
        }

        return [.. invoices.Select(invoice => AsSyncEndpointReadsIt(invoice!))];
    }

    private static OfflineSaleSyncCommand AsSyncEndpointReadsIt(OfflineSaleSyncCommand invoice)
    {
        if (invoice.Items is null)
        {
            return invoice;
        }

        return invoice with
        {
            Items = [.. invoice.Items.Select(line => line.NormalizeForSubmission(invoice.FrozenReceipt))],
        };
    }
}
