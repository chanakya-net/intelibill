using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Integration.Tests;

public abstract class GstReturnTestBase(
    PostgreSqlTestFixture fixture, Action<IServiceCollection>? extraServices = null)
    : BusinessPostingPeriodTestBase(fixture, services =>
    {
        RegisterTestFiguresSources(services);
        extraServices?.Invoke(services);
    })
{
    private protected const string ValidArn = "AA291026123456A";
    private protected const string SecondValidArn = "AA291126654321B";

    private static void RegisterTestFiguresSources(IServiceCollection services)
    {
        services.RemoveAll<IGstReturnFiguresSource>();
        services.AddScoped<IGstReturnFiguresSource>(sp =>
            new LedgerSnapshotFiguresSource(sp.GetRequiredService<ApplicationDbContext>(), GstReturnType.Gstr1));
        services.AddScoped<IGstReturnFiguresSource>(sp =>
            new LedgerSnapshotFiguresSource(sp.GetRequiredService<ApplicationDbContext>(), GstReturnType.Iff));
        services.AddScoped<IGstReturnFiguresSource>(sp =>
            new LedgerSnapshotFiguresSource(sp.GetRequiredService<ApplicationDbContext>(), GstReturnType.Gstr3b));
    }

    private protected async Task<string> ComputeCurrentHashAsync(
        Shop shop,
        GstReturnType returnType,
        GstPeriodKind periodKind,
        DateOnly periodStart)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var gstin = await db.Shops.AsNoTracking()
            .Where(s => s.Id == shop.ShopId)
            .Select(s => s.GstNumber!)
            .SingleAsync();
        var periodEnd = GstReturnPeriodRules.PeriodEndOf(periodKind, periodStart);
        var key = new GstReturnPeriodKey(shop.ShopId, gstin, returnType, periodKind, periodStart, periodEnd);
        var source = new LedgerSnapshotFiguresSource(db, returnType);
        var figures = await source.ComputeAsync(key);
        Assert.False(figures.IsError);

        await tx.RollbackAsync();
        return figures.Value.Hash;
    }

    private protected static async Task<JsonElement> PrepareReturnAsync(
        Shop shop,
        string slug,
        string period,
        string expectedHash,
        string? operationKey = null)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/gst-returns/{slug}/{period}/prepare", new
        {
            expectedHash,
            operationKey = operationKey ?? $"prep-{Guid.NewGuid():N}",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonElement.Parse(content).Clone();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected static async Task<JsonElement> FileReturnAsync(
        Shop shop,
        string slug,
        string period,
        string expectedHash,
        DateOnly filedOn,
        string arn = ValidArn,
        string? operationKey = null)
#pragma warning restore IB1004
    {
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/gst-returns/{slug}/{period}/file", new
        {
            expectedHash,
            arn,
            filedOn = filedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            operationKey = operationKey ?? $"file-{Guid.NewGuid():N}",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonElement.Parse(content).Clone();
    }

    private protected static async Task DeclareQrmpAsync(Shop shop, DateOnly effectiveFrom)
    {
        using var response = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{shop.ShopId}/gst-filing-profile", new
        {
            effectiveFrom = effectiveFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            filingFrequency = "Quarterly",
            turnoverBand = "UpToFiveCrore",
            expectedRevision = 0,
            reason = "Opted into QRMP scheme",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
    }

    private protected static object GstOfflinePayload(
        string clientSaleId,
        string invoiceNumber,
        Stock stock,
        DateTimeOffset soldAt,
        Guid issuer,
        Guid? customerId = null) => new
        {
            clientSaleId,
            invoiceNumber,
            customerId,
            soldAt,
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            subtotalBeforeDiscount = 100m,
            totalBeforeDiscount = 118m,
            totalDiscountAmount = 0m,
            totalTaxAmount = 18m,
            totalAmount = 118m,
            saleDiscountOverrideType = (int)InstantDiscountType.None,
            saleDiscountOverrideValue = 0m,
            calculationVersion = 1,
            issuedByUserId = issuer,
            items = new[]
        {
            new
            {
                barcode = stock.Barcode,
                batchNumber = "B-001",
                itemName = stock.ItemName,
                hsnCode = "1006",
                quantity = 1m,
                costPrice = 80m,
                salesPrice = 100m,
                mrp = 120m,
                taxRatePercent = 18m,
                isPriceIncludingTax = false,
                inventoryBatchId = stock.BatchId,
                preTaxAmountBeforeDiscount = 100m,
                itemDiscountAmount = 0m,
                saleDiscountAmount = 0m,
                taxableAmount = 100m,
                taxAmount = 18m,
                totalAmount = 118m,
                itemDiscountOverrideType = (int)InstantDiscountType.None,
                itemDiscountOverrideValue = 0m,
            },
        },
        };

    private protected static void AssertOfflineSynced(JsonElement syncResult)
    {
        var status = syncResult.GetProperty("status").GetString();
        Assert.Equal("created", status);
    }

    private protected static async Task<string[]> ReserveLeaseNumbersAsync(Shop shop, int count = 5)
    {
        using var reserved = await SendAsync(shop, HttpMethod.Post, "/api/sales/invoice-leases/reserve", new
        {
            deviceId = "till-1",
            blockSize = Math.Max(count, 25),
        });
        var body = await reserved.Content.ReadAsStringAsync();
        Assert.True(reserved.IsSuccessStatusCode, body);
        var lease = JsonElement.Parse(body);
        var prefix = lease.GetProperty("prefix").GetString()!;
        var start = lease.GetProperty("rangeStart").GetInt32();
        var padding = lease.GetProperty("numberPadding").GetInt32();
        return Enumerable.Range(0, count)
            .Select(i => $"{prefix}{(start + i).ToString($"D{padding}", System.Globalization.CultureInfo.InvariantCulture)}")
            .ToArray();
    }

    private protected static async Task<Guid> AddRegisteredCustomerAsync(Shop shop)
    {
        var buyerGstin = TestTaxProfile.NewGstin();
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Registered B2B Buyer",
            phoneNumber = $"+91{Random.Shared.NextInt64(7_000_000_000, 9_999_999_999)}",
            address = "10 Residency Road",
            gstin = buyerGstin,
            stateCode = buyerGstin[..2],
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        return JsonElement.Parse(content).GetProperty("customerId").GetGuid();
    }

    private sealed class LedgerSnapshotFiguresSource(
        ApplicationDbContext db,
        GstReturnType returnType) : IGstReturnFiguresSource
    {
        public GstReturnType Type => returnType;

        public async Task<ErrorOr<GstReturnFigures>> ComputeAsync(
            GstReturnPeriodKey key,
            CancellationToken cancellationToken = default)
        {
            var months = GstReturnPeriodRules
                .CoveredMonths(key.PeriodKind, key.PeriodStart)
                .Select(m => GstReturnMonth.Of(m).Value)
                .ToArray();

            var query = db.GstOutwardLines
                .AsNoTracking()
                .Where(l => l.ShopId == key.ShopId
                    && l.Gstin == key.Gstin
                    && months.Contains(l.ReturnPeriod));

            if (returnType == GstReturnType.Iff)
            {
                query = query.Where(l => l.BuyerGstin != null);
            }

            var lines = await query
                .OrderBy(l => l.ReturnPeriod)
                .ThenBy(l => l.DocNumber)
                .ThenBy(l => l.EntryKind)
                .ThenBy(l => l.LineNumber)
                .Select(l => new
                {
                    l.ReturnPeriod,
                    l.DocKind,
                    l.EntryKind,
                    l.DocNumber,
                    l.DocDate,
                    l.BuyerGstin,
                    l.LineNumber,
                    l.TaxableValue,
                    l.Igst,
                    l.Cgst,
                    l.SgstUtgst,
                    l.InvoiceValue,
                })
                .ToListAsync(cancellationToken);

            var canonicalJson = JsonSerializer.Serialize(new
            {
                returnType = key.ReturnType.ToString(),
                periodStart = key.PeriodStart.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                periodEnd = key.PeriodEnd.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                lines,
            });
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson)));
            return new GstReturnFigures(canonicalJson, hash);
        }
    }
}
