using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class FinanceAttentionTests
{
    /// <summary>
    /// Every verified online or manual payment with no accounting invoice appears once per order from its first
    /// confirmation issuance time. Exact microsecond due boundaries follow Reporting:InvoiceIssuanceTarget, zero is
    /// immediate, absent/invalid config is explicit even on an empty page, preview leaves the item visible, and
    /// committed upload (including after supersession) clears only that order.
    /// </summary>
    [Fact]
    public async Task MissingInvoiceUsesConfiguredTargetAndConfirmedUpload()
    {
        await AssertConfiguredTargetAndUploadLifecycleAsync();
        await AssertZeroPolicyIsImmediateAsync();
        await AssertPolicyGapIsExplicitAsync(null, "NotConfigured", "TargetNotConfigured");
        await AssertPolicyGapIsExplicitAsync("-01:00:00", "Invalid", "TargetInvalid");
    }

    private async Task AssertConfiguredTargetAndUploadLifecycleAsync()
    {
        var configuredSettings = new Dictionary<string, string?>(ManualPaymentTests.Settings)
        {
            ["Reporting:InvoiceIssuanceTarget"] = "1.00:00:00",
        };
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, configuredSettings);
        var online = await fixture.PackageAsync(2, ["Online North", "Online South"]);
        var manual = await fixture.PackageAsync(1, ["Manual Branch"]);
        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);

        // Even an empty page emits the explicit configured policy.
        var empty = await ReadAttentionAsync(billing, Route);
        AssertPolicy(empty, "Configured", "1.00:00:00");
        Assert.Empty(empty.GetProperty("items").EnumerateArray());

        // One verified online purchase and one verified manual payment, each missing an accounting invoice.
        var (onlineQuote, _) = await PurchaseAsync(online, "Month");
        var manualQuote = await AcceptAsync(manual, await FirstQuoteAsync(manual, "Month"));
        fixture.At(Instant.AddMinutes(5));
        using (var receipt = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(manualQuote),
                   ManualPaymentTests.Receipt(manualQuote, Instant.AddMinutes(4))))
        {
            Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        }

        // Before the target boundary (1 microsecond short), online is WithinTarget with exact dueAt.
        var expectedDue = Instant.AddDays(1);
        fixture.At(expectedDue.AddTicks(-10));
        var beforeDue = await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice");
        AssertPolicy(beforeDue, "Configured", "1.00:00:00");
        var beforeRows = Items(beforeDue, "MissingInvoice");
        Assert.Equal(2, beforeRows.Length);
        var onlineRow = SingleItem(beforeRows, onlineQuote.OrderId);
        Assert.Equal("WithinTarget", onlineRow.GetProperty("status").GetString());
        Assert.Equal(Instant, onlineRow.GetProperty("sourceAt").GetDateTimeOffset());
        Assert.Equal(expectedDue, onlineRow.GetProperty("dueAt").GetDateTimeOffset());
        AssertAction(onlineRow, "UploadAccountingInvoice", online.Account, orderId: onlineQuote.OrderId);
        var manualRow = SingleItem(beforeRows, manualQuote.OrderId);
        Assert.Equal("WithinTarget", manualRow.GetProperty("status").GetString());
        Assert.Equal(Instant.AddMinutes(5), manualRow.GetProperty("sourceAt").GetDateTimeOffset());
        Assert.Equal(Instant.AddMinutes(5).AddDays(1), manualRow.GetProperty("dueAt").GetDateTimeOffset());
        AssertAction(manualRow, "UploadAccountingInvoice", manual.Account, orderId: manualQuote.OrderId);

        // At exact dueAt (evaluatedAt >= firstConfirmationIssuedAt + target), online flips to Due; manual stays WithinTarget.
        fixture.At(expectedDue);
        var atDue = await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice");
        var atDueRows = Items(atDue, "MissingInvoice");
        Assert.Equal("Due", SingleItem(atDueRows, onlineQuote.OrderId).GetProperty("status").GetString());
        Assert.Equal("WithinTarget", SingleItem(atDueRows, manualQuote.OrderId).GetProperty("status").GetString());

        await VerifyUploadAndPreviewAsync(fixture, billing, onlineQuote, manualQuote, expectedDue);
    }

    private static async Task VerifyUploadAndPreviewAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        Shared.Contracts.V1.CheckoutQuoteV1 onlineQuote,
        Shared.Contracts.V1.CheckoutQuoteV1 manualQuote,
        DateTimeOffset expectedDue)
    {
        // Preview leaves the missing-invoice item visible.
        var docPath = InvoiceAttachmentTests.Path(onlineQuote);
        var pdf1 = InvoiceAttachmentTests.Pdf();
        var meta1 = InvoiceAttachmentTests.Metadata(pdf1);
        meta1["issuedOn"] = DateOnly.FromDateTime(expectedDue.UtcDateTime);
        using (var preview = await ComplimentaryGrantFixture.PostAsync(billing, docPath + "/preview", meta1))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            var previewBody = await preview.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(2, Items(await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice"), "MissingInvoice").Length);

            // Committed v1 upload clears onlineQuote while leaving manualQuote visible.
            var command = new Dictionary<string, object>(meta1)
            {
                ["operationKey"] = Guid.NewGuid(),
                ["previewDigest"] = previewBody.GetProperty("previewDigest").GetString()!,
                ["confirmed"] = true,
            };
            using var uploaded = await UploadPdfAsync(billing, docPath, command, pdf1);
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            var v1 = await uploaded.Content.ReadFromJsonAsync<JsonElement>();
            var v1Id = v1.GetProperty("versionId").GetGuid();

            var afterV1 = Items(await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice"), "MissingInvoice");
            var onlyManual = Assert.Single(afterV1);
            Assert.Equal(manualQuote.OrderId, onlyManual.GetProperty("orderId").GetGuid());

            // Superseding to v2 preserves history and keeps onlineQuote cleared.
            var pdf2 = InvoiceCorrectionTests.DistinctPdf("Corrected invoice v2 for FinanceAttention");
            var meta2 = InvoiceCorrectionTests.SupersedeMetadata(
                pdf2,
                "fixture-invoice-v2.pdf",
                InvoiceCorrectionTests.SecondIssuer,
                InvoiceCorrectionTests.SecondReference,
                DateOnly.FromDateTime(expectedDue.UtcDateTime),
                InvoiceCorrectionTests.SecondReason);
            var supPreview = await InvoiceCorrectionTests.PreviewSupersedeAsync(billing, docPath, v1Id, meta2);
            var supDigest = supPreview.GetProperty("previewDigest").GetString()!;
            await InvoiceCorrectionTests.SupersedeAsync(billing, docPath, v1Id, meta2, supDigest, pdf2);
        }

        var afterV2 = Items(await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice"), "MissingInvoice");
        Assert.Equal(manualQuote.OrderId, Assert.Single(afterV2).GetProperty("orderId").GetGuid());
        Assert.Equal(2L, await fixture.CountAsync("billing_document_versions"));
        Assert.Equal(2L, await fixture.CountAsync("payment_confirmations"));
    }

    private async Task AssertZeroPolicyIsImmediateAsync()
    {
        var zeroSettings = new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
        {
            ["Reporting:InvoiceIssuanceTarget"] = "00:00:00",
        };
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, zeroSettings);
        var pkg = await fixture.PackageAsync(1, ["Zero Target Branch"]);
        var (quote, _) = await PurchaseAsync(pkg, "Month");
        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);
        var response = await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice");
        AssertPolicy(response, "Configured", "00:00:00");
        var row = Assert.Single(Items(response, "MissingInvoice"));
        Assert.Equal(quote.OrderId, row.GetProperty("orderId").GetGuid());
        Assert.Equal("Due", row.GetProperty("status").GetString());
        Assert.Equal(Instant, row.GetProperty("dueAt").GetDateTimeOffset());
    }

    private async Task AssertPolicyGapIsExplicitAsync(string? rawValue, string expectedPolicyStatus, string expectedRowStatus)
    {
        var settings = rawValue is null
            ? null
            : new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
            {
                ["Reporting:InvoiceIssuanceTarget"] = rawValue,
            };
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, settings);
        var paid = await fixture.PackageAsync(1, ["Gap Invoice Branch"]);
        var claimed = await AcceptedAsync(fixture, "Gap Claimed Branch");
        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);

        var empty = await ReadAttentionAsync(billing, Route);
        AssertPolicy(empty, expectedPolicyStatus, null);

        var (paidQuote, _) = await PurchaseAsync(paid, "Month");
        var attempt = await StartPaymentAsync(claimed.Package, claimed.Quote);
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.VerifyAsync(claimed.Package.Payer.Client, claimed.Quote, attempt, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");

        var full = await ReadAttentionAsync(billing, Route);
        AssertPolicy(full, expectedPolicyStatus, null);
        var invoice = Assert.Single(Items(full, "MissingInvoice"));
        Assert.Equal(paidQuote.OrderId, invoice.GetProperty("orderId").GetGuid());
        Assert.Equal(expectedRowStatus, invoice.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, invoice.GetProperty("dueAt").ValueKind);
        // Other categories remain fully visible despite the missing/invalid invoice policy.
        Assert.Single(Items(full, "UnknownCapture"));
    }

    internal static void AssertPolicy(JsonElement response, string status, string? targetDuration)
    {
        var policy = response.GetProperty("invoiceIssuancePolicy");
        Assert.Equal(status, policy.GetProperty("status").GetString());
        if (targetDuration is null)
        {
            Assert.Equal(JsonValueKind.Null, policy.GetProperty("targetDuration").ValueKind);
            return;
        }

        Assert.Equal(targetDuration, policy.GetProperty("targetDuration").GetString());
    }

    private static async Task<HttpResponseMessage> UploadPdfAsync(
        SessionRefreshCookieBrowser billing,
        string path,
        object command,
        byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        form.Add(JsonContent.Create(command), "command");
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        var content = new ByteArrayContent(bytes);
#pragma warning restore CA2000
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(content, "content", "fixture-invoice.pdf");
        return await billing.SendAsync(HttpMethod.Post, path, form, await CatalogueAdminFixture.ProofAsync(billing));
    }
}

public sealed class InvoiceIssuanceTargetPolicyTests
{
    [Theory]
    [InlineData("-01:00:00")]
    [InlineData("00:00:00.0000001")]
    [InlineData("9999999.00:00:00")]
    public void InvalidInvoiceIssuanceTargetRemainsExplicit(string rawTarget)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Reporting:InvoiceIssuanceTarget"] = rawTarget,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLicensingInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var snapshot = provider.GetRequiredService<IInvoiceIssuanceTargetPolicy>().Read();

        Assert.Equal(InvoiceIssuancePolicyV1.Invalid, snapshot.Status);
        Assert.Null(snapshot.Target);
        Assert.Null(snapshot.TargetDuration);
    }
}
