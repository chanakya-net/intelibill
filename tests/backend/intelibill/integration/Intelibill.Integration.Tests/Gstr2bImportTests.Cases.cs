using System.Net;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class Gstr2bImportTests
{
    [Theory]
    [InlineData("FlagSupplier", null, "Open")]
    [InlineData("Defer", null, "Resolved")]
    [InlineData("MarkIneligible", "Section175", "Resolved")]
    public async Task CaseAction_RecordsOneAuditEventAndEnforcesVersion(string action, string? ineligibility, string expectedStatus)
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        await ImportAsync(shop, Statement(gstin, TestTaxProfile.NewGstin(), 100m), Guid.NewGuid());
        var item = await OnlyCaseAsync(shop);
        var id = item.GetProperty("id").GetGuid();
        var request = new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = item.GetProperty("version").GetUInt32(),
            action,
            reason = "Purchase evidence reviewed",
            ineligibilityReason = ineligibility,
        };
        var actionUrl = $"{Route}/cases/{id}/actions";
        using var applied = await SendAsync(shop, HttpMethod.Post, actionUrl, request);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        using var repeated = await SendAsync(shop, HttpMethod.Post, actionUrl, request);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using var stale = await SendAsync(shop, HttpMethod.Post, actionUrl, new
        {
            operationId = Guid.NewGuid(),
            request.expectedVersion,
            request.action,
            request.reason,
            request.ineligibilityReason,
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var detail = await GetJsonAsync(shop, $"{Route}/cases/{id}");
        Assert.Equal(expectedStatus, detail.RootElement.GetProperty("status").GetString());
        var audit = Assert.Single(detail.RootElement.GetProperty("events").EnumerateArray());
        Assert.Equal(action, audit.GetProperty("action").GetString());
        if (action == "Defer")
        {
            Assert.Equal("2026-11", detail.RootElement.GetProperty("deferredToPeriod").GetString());
        }
    }

    [Theory]
    [InlineData("BookNewBill")]
    [InlineData("LinkToBill")]
    public async Task RealPair_IsClaimableAndNotRepeatedAfterPreparingTheEarlierMonth(string action)
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        var supplierId = await CreateSupplierAsync(shop, supplier);
        await ImportAsync(shop, Statement(gstin, supplier, 100m), Guid.NewGuid());
        var item = await OnlyCaseAsync(shop);
        var id = item.GetProperty("id").GetGuid();

        Clock.Set(Utc(2026, 11, 18, 8, 1));
        var bill = await RecordBillAsync(shop, supplierId);
        var request = new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = item.GetProperty("version").GetUInt32(),
            action,
            reason = "Checked supplier original",
            supplierBillId = bill,
        };
        using var response = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{id}/actions", request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        var month = new GstReturnMonth(202610);
        var claims = await ClaimsAsync(shop, gstin, month);
        var claim = Assert.Single(claims);
        Assert.Equal(bill, claim.SupplierBillId);
        Assert.True(claim.IsOrdinaryClaim);

        var preparedHash = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr3b, GstPeriodKind.Month, month.FirstDay);
        await PrepareReturnAsync(shop, "gstr3b", October, preparedHash);
        Clock.Set(Utc(2026, 12, 4, 8, 0));

        var november = JsonSerializer.SerializeToElement(new
        {
            data = new
            {
                gstin,
                rtnprd = "112026",
                gendt = "04-12-2026",
                docdata = new { b2b = Array.Empty<object>() },
            },
        });
        using var next = await SendAsync(shop, HttpMethod.Post, $"{Route}/imports", new
        {
            operationId = Guid.NewGuid(),
            period = "2026-11",
            format = "json",
            document = november,
        });
        Assert.True(next.IsSuccessStatusCode, await next.Content.ReadAsStringAsync());
        using var matches = await GetJsonAsync(shop, $"{Route}/matches?period=2026-11");
        Assert.Empty(matches.RootElement.GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("BILL/0001", "first-reference", true)]
    [InlineData("BILL-1", "first-reference", false)]
    [InlineData("BILL/0001", "second-reference", false)]
    public async Task Reimport_RestoresOnlyThePortalDocumentExplicitlySelected(string number, string irn, bool sameEvidence)
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        var bill = await RecordBillAsync(shop, await CreateSupplierAsync(shop, supplier));
        await ImportAsync(shop, ReviewStatement(gstin, supplier, [("BILL/0001", "first-reference"), ("BILL-1", "second-reference")]),
            Guid.NewGuid());
        var item = await OnlyCaseAsync(shop);
        var id = item.GetProperty("id").GetGuid();
        using var detail = await GetJsonAsync(shop, $"{Route}/cases/{id}");
        var selected = Assert.Single(detail.RootElement.GetProperty("portalChoices").EnumerateArray(),
            choice => choice.GetProperty("documentNumber").GetString() == "BILL/0001");
        using var linked = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{id}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = item.GetProperty("version").GetUInt32(),
            action = "LinkToBill",
            reason = "Confirmed the printed document",
            supplierBillId = bill,
            gstr2bLineId = selected.GetProperty("id").GetGuid(),
        });
        Assert.True(linked.IsSuccessStatusCode, await linked.Content.ReadAsStringAsync());

        await ImportAsync(shop, ReviewStatement(gstin, supplier, [(number, irn)]), Guid.NewGuid());

        var refreshed = await OnlyCaseAsync(shop);
        Assert.Equal(sameEvidence ? "Resolved" : "Open", refreshed.GetProperty("status").GetString());
        Assert.Equal(sameEvidence ? 1 : 0, (await ClaimsAsync(shop, gstin, new GstReturnMonth(202610))).Count);
    }

    private static JsonElement ReviewStatement(string gstin, string supplier, (string Number, string Irn)[] documents) =>
        JsonSerializer.SerializeToElement(new
        {
            gstin,
            rtnprd = "102026",
            docdata = new
            {
                b2b = new[] { new
                {
                    ctin = supplier,
                    inv = documents.Select(document => new
                    {
                        inum = document.Number, irn = document.Irn, dt = "18-10-2026",
                        val = 168m, pos = "29", rev = "N", itcavl = "Y", txval = 150m, cgst = 9m, sgst = 9m,
                    }),
                } },
            },
        });

    [Fact]
    public async Task Rematch_UsesTheAuditSelectionWhenALegacyConfirmationPointsToAnotherDocument()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        var bill = await RecordBillAsync(shop, await CreateSupplierAsync(shop, supplier));
        await ImportAsync(shop, ReviewStatement(gstin, supplier, [("BILL/0001", "first-reference"), ("BILL-1", "second-reference")]),
            Guid.NewGuid());
        var item = await OnlyCaseAsync(shop);
        var id = item.GetProperty("id").GetGuid();
        using var detail = await GetJsonAsync(shop, $"{Route}/cases/{id}");
        var choices = detail.RootElement.GetProperty("portalChoices").EnumerateArray().ToArray();
        var original = Assert.Single(choices, choice => choice.GetProperty("documentNumber").GetString() == "BILL/0001")
            .GetProperty("id").GetGuid();
        var replacement = Assert.Single(choices, choice => choice.GetProperty("documentNumber").GetString() == "BILL-1")
            .GetProperty("id").GetGuid();
        using var linked = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{id}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = item.GetProperty("version").GetUInt32(),
            action = "LinkToBill",
            reason = "Confirmed the original printed document",
            supplierBillId = bill,
            gstr2bLineId = original,
        });
        linked.EnsureSuccessStatusCode();
        await SetLegacySelectionAsync(shop, id, replacement);

        using var rematched = await SendAsync(shop, HttpMethod.Post, $"{Route}/{October}/rematch", new { operationId = Guid.NewGuid() });
        Assert.True(rematched.IsSuccessStatusCode, await rematched.Content.ReadAsStringAsync());
        var claims = await ClaimsAsync(shop, gstin, new GstReturnMonth(202610));
        Assert.Equal(original, Assert.Single(claims).Gstr2bLineId);
    }

    private async Task SetLegacySelectionAsync(Shop shop, Guid caseId, Guid lineId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);
        var item = await db.Gstr2bMatchCases.AsTracking().SingleAsync(item => item.Id == caseId);
        item.RefreshLinkedLine(lineId, new string('a', 64));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    [Fact]
    public async Task ReverseChargeRecord_DoesNotSuggestAnImsAction()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        var statement = JsonSerializer.SerializeToElement(new
        {
            gstin,
            rtnprd = "102026",
            docdata = new
            {
                b2b = new[] { new
                {
                    ctin = supplier,
                    inv = new[] { new
                    {
                        inum = "RCM-01", dt = "18-10-2026", val = 100m, pos = "29",
                        rev = "Y", itcavl = "Y", txval = 100m, cgst = 9m, sgst = 9m,
                    } },
                } },
            },
        });
        await ImportAsync(shop, statement, Guid.NewGuid());
        var item = await OnlyCaseAsync(shop);
        using var reviewed = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{item.GetProperty("id").GetGuid()}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = item.GetProperty("version").GetUInt32(),
            action = "MarkIneligible",
            ineligibilityReason = "NotOurInvoice",
            reason = "Investigate the reverse-charge bill",
        });
        reviewed.EnsureSuccessStatusCode();

        using var matches = await GetJsonAsync(shop, $"{Route}/matches?period={October}");
        var match = Assert.Single(matches.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("NoAction", match.GetProperty("imsAdvice").GetString());
    }

    [Theory]
    [InlineData("Defer", null)]
    [InlineData("MarkIneligible", "Section175")]
    public async Task ExactMatchAfterReimport_PreservesHumanDisposition(string action, string? ineligibility)
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        await RecordBillAsync(shop, await CreateSupplierAsync(shop, supplier));
        await ImportAsync(shop, Statement(gstin, supplier, 150m), Guid.NewGuid());
        var item = await OnlyCaseAsync(shop);
        var id = item.GetProperty("id").GetGuid();
        Assert.Equal("MatchedWithDifference", item.GetProperty("outcome").GetString());
        using var reviewed = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{id}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = item.GetProperty("version").GetUInt32(),
            action,
            ineligibilityReason = ineligibility,
            reason = "Keep this bill out of the current period",
        });
        reviewed.EnsureSuccessStatusCode();
        await ImportAsync(shop, Statement(gstin, supplier, 100m), Guid.NewGuid());

        var exact = await OnlyCaseAsync(shop);
        Assert.Equal(id, exact.GetProperty("id").GetGuid());
        Assert.Equal("Matched", exact.GetProperty("outcome").GetString());
        Assert.Equal("Resolved", exact.GetProperty("status").GetString());
        Assert.Equal(action, exact.GetProperty("resolution").GetString());
        Assert.Empty(await ClaimsAsync(shop, gstin, new GstReturnMonth(202610)));
    }

    [Theory]
    [InlineData("MarkIneligible", "Section175")]
    [InlineData("Defer", null)]
    public async Task Link_CannotBypassDispositionOnOtherCase(string action, string? ineligibility)
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        var bill = await RecordBillAsync(shop, await CreateSupplierAsync(shop, supplier), "BOOK2");
        await ImportAsync(shop, Statement(gstin, supplier, 100m), Guid.NewGuid());
        using var cases = await GetJsonAsync(shop, $"{Route}/cases?period={October}");
        var items = cases.RootElement.GetProperty("items").EnumerateArray().ToArray();
        var books = Assert.Single(items, item => item.GetProperty("outcome").GetString() == "OnlyInBooks");
        var portal = Assert.Single(items, item => item.GetProperty("outcome").GetString() == "OnlyIn2B");

        using var disposition = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{books.GetProperty("id").GetGuid()}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = books.GetProperty("version").GetUInt32(),
            action,
            ineligibilityReason = ineligibility,
            reason = "Do not claim in this period",
        });
        disposition.EnsureSuccessStatusCode();

        using var attempted = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{portal.GetProperty("id").GetGuid()}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = portal.GetProperty("version").GetUInt32(),
            action = "LinkToBill",
            supplierBillId = bill,
            reason = "Attempt to link a bill with an existing disposition",
        });
        Assert.Equal(HttpStatusCode.Conflict, attempted.StatusCode);
        Assert.Contains("Gstr2b.SubjectAlreadyReviewed", await attempted.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await ClaimsAsync(shop, gstin, new GstReturnMonth(202610)));
    }

    [Fact]
    public async Task Link_CannotBypassInactiveDispositionAfterNewImport()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var correctSupplier = TestTaxProfile.NewGstin();
        var bill = await RecordBillAsync(shop, await CreateSupplierAsync(shop, correctSupplier));
        await ImportAsync(shop, Statement(gstin, TestTaxProfile.NewGstin(), 100m), Guid.NewGuid());
        var mismatch = await OnlyCaseAsync(shop);
        Assert.Equal("GstinMismatch", mismatch.GetProperty("outcome").GetString());

        var action = $"{Route}/cases/{mismatch.GetProperty("id").GetGuid()}/actions";
        using var deniedCredit = await SendAsync(shop, HttpMethod.Post, action, new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = mismatch.GetProperty("version").GetUInt32(),
            action = "MarkIneligible",
            ineligibilityReason = "Section175",
            reason = "Do not claim in this period",
        });
        deniedCredit.EnsureSuccessStatusCode();

        await ImportAsync(shop, Statement(gstin, correctSupplier, 100m, "UNPAIRED"), Guid.NewGuid());
        using var cases = await GetJsonAsync(shop, $"{Route}/cases?period={October}&outcome=OnlyIn2B");
        var portal = Assert.Single(cases.RootElement.GetProperty("items").EnumerateArray());
        using var link = await SendAsync(shop, HttpMethod.Post, $"{Route}/cases/{portal.GetProperty("id").GetGuid()}/actions", new
        {
            operationId = Guid.NewGuid(),
            expectedVersion = portal.GetProperty("version").GetUInt32(),
            action = "LinkToBill",
            supplierBillId = bill,
            reason = "Attempt to bypass a prior review",
        });
        Assert.Equal(HttpStatusCode.Conflict, link.StatusCode);
        Assert.Contains("Gstr2b.SubjectAlreadyReviewed", await link.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static async Task<JsonElement> OnlyCaseAsync(Shop shop)
    {
        using var doc = await GetJsonAsync(shop, $"{Route}/cases?period={October}");
        return Assert.Single(doc.RootElement.GetProperty("items").EnumerateArray()).Clone();
    }

    private static async Task<Guid> CreateSupplierAsync(Shop shop, string gstin)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/suppliers", new
        {
            name = "Reconciliation supplier",
            address = "20 MG Road",
            city = "Bengaluru",
            pin = "560001",
            registrationType = "Regular",
            stateCode = "29",
            gstin,
            isActive = true,
        });
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("supplierId").GetGuid();
    }

    private static async Task<Guid> RecordBillAsync(Shop shop, Guid supplierId, string number = "bill-1")
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/supplier-bills", new
        {
            supplierId,
            operationKey = Guid.NewGuid(),
            documentType = "Invoice",
            supplierDocumentNumber = number,
            supplierDocumentDate = "2026-10-18",
            bookingDate = "2026-10-18",
            documentTotal = 118m,
            lines = new[]
            {
                new
                {
                    description = "Purchased goods", hsnSac = "1006", uqc = "NOS", quantity = 1m, supplyClass = "Taxable",
                    taxableValue = 100m, ratePercent = 18m, itcEligibility = "Eligible", itcNature = "Inputs",
                },
            },
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<IReadOnlyList<Gstr2bItcClaim>> ClaimsAsync(Shop shop, string gstin, GstReturnMonth month)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);
        return await scope.ServiceProvider.GetRequiredService<IGstr2bItcReadModel>()
            .ListClaimsAsync(new Gstr2bPeriodKey(shop.ShopId, gstin, month), CancellationToken.None);
    }
}
