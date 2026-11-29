using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class InvoiceDownloadTests
{
    [Fact]
    public async Task BytesAndHashStayIdenticalAcrossRepeatedReadsAndLaterEdits()
    {
        await using var fixture = await InvoiceAttachmentTests.StartAsync(database);
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        using var billing = await InvoiceAttachmentTests.SignInBillingAsync(fixture);
        var pdf = InvoiceAttachmentTests.Pdf();
        var uploaded = await InvoiceAttachmentTests.AttachAsync(billing, InvoiceAttachmentTests.Path(purchase.Quote), pdf);
        var versionId = uploaded.GetProperty("versionId").GetGuid();

        var listPath = DocumentsPath(purchase.Quote);
        var contentPath = $"{listPath}/{versionId:D}/content";
        var originalList = (await purchase.Payer.Client.GetFromJsonAsync<JsonElement>(listPath)).GetRawText();
        var firstBytes = await purchase.Payer.Client.GetByteArrayAsync(contentPath);
        Assert.Equal(pdf, firstBytes);

        await PaymentConfirmationTests.MutateAsync(fixture, purchase);
        fixture.CheckoutClock.Now += TimeSpan.FromDays(15);

        var secondList = (await purchase.Payer.Client.GetFromJsonAsync<JsonElement>(listPath)).GetRawText();
        var secondBytes = await purchase.Payer.Client.GetByteArrayAsync(contentPath);
        Assert.Equal(originalList, secondList);
        Assert.Equal(firstBytes, secondBytes);
        Assert.Equal(InvoiceAttachmentTests.Hash(pdf), InvoiceAttachmentTests.Hash(secondBytes));
    }

    [Fact]
    public async Task MaximumSizeDocumentPassesTheRelayBound()
    {
        await using var fixture = await InvoiceAttachmentTests.StartAsync(database);
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        using var billing = await InvoiceAttachmentTests.SignInBillingAsync(fixture);
        var maxPdf = InvoiceAttachmentTests.Pdf(InvoiceAttachmentTests.MaxBytes);
        Assert.Equal(InvoiceAttachmentTests.MaxBytes, maxPdf.Length);
        var uploaded = await InvoiceAttachmentTests.AttachAsync(billing, InvoiceAttachmentTests.Path(purchase.Quote), maxPdf);
        var versionId = uploaded.GetProperty("versionId").GetGuid();

        using var response = await purchase.Payer.Client.GetAsync($"{DocumentsPath(purchase.Quote)}/{versionId:D}/content");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var downloaded = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(InvoiceAttachmentTests.MaxBytes, downloaded.Length);
        Assert.Equal(maxPdf, downloaded);
        Assert.Equal(InvoiceAttachmentTests.Hash(maxPdf), InvoiceAttachmentTests.Hash(downloaded));
    }
}
