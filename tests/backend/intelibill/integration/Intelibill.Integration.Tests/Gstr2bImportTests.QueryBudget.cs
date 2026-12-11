using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class Gstr2bImportTests
{
    [Fact]
    public async Task SummaryAndExport_QueryCountDoesNotGrowWithDocumentCount()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        await using var scope = _factory.Services.CreateAsyncScope();
        var counter = scope.ServiceProvider.GetServices<IInterceptor>().OfType<ReportQueryCounter>().Single();

        await ImportAsync(shop, Statement(gstin, supplier, 100m), Guid.NewGuid());
        var first = await MeasureReadsAsync(shop, counter);

        await ImportAsync(shop, MultiDocumentStatement(gstin, supplier), Guid.NewGuid());
        var second = await MeasureReadsAsync(shop, counter);

        Assert.Equal(first, second);
        Assert.InRange(second.Summary, 1, 10);
        Assert.InRange(second.Export, 1, 10);
    }

    private static JsonElement MultiDocumentStatement(string gstin, string supplier) => JsonSerializer.SerializeToElement(new
    {
        data = new
        {
            gstin,
            rtnprd = "102026",
            docdata = new
            {
                b2b = new[]
                {
                    new
                    {
                        ctin = supplier,
                        inv = Enumerable.Range(1, 48).Select(number => new
                        {
                            inum = "B-" + number.ToString(CultureInfo.InvariantCulture),
                            dt = "18-10-2026",
                            val = 118m,
                            pos = "29",
                            rev = "N",
                            itcavl = "Y",
                            txval = 100m,
                            cgst = 9m,
                            sgst = 9m,
                        }).ToArray(),
                    },
                },
            },
        },
    });

    private static async Task<(int Summary, int Export)> MeasureReadsAsync(Shop shop, ReportQueryCounter counter)
    {
        counter.Take();
        using var summary = await SendAsync(shop, HttpMethod.Get, $"{Route}/summary?period={October}");
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        var summaryQueries = counter.Take();
        using var export = await SendAsync(shop, HttpMethod.Get, $"{Route}/export?period={October}&kind=reconciliation&format=xlsx");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        return (summaryQueries, counter.Take());
    }

    private sealed class ReportQueryCounter : DbCommandInterceptor
    {
        private int count;

        internal int Take() => Interlocked.Exchange(ref count, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("gstr2b_", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref count);
            }

            return ValueTask.FromResult(result);
        }
    }
}
