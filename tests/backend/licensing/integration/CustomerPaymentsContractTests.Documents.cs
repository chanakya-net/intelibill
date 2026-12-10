namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CustomerPaymentsContractTests
{
    [Fact]
    public async Task Billing_document_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync();
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        using var billing = await InvoiceAttachmentTests.SignInBillingAsync(fixture);
        var adminPath = InvoiceAttachmentTests.Path(purchase.Quote);
        var first = (await InvoiceAttachmentTests.AttachAsync(billing, adminPath, InvoiceAttachmentTests.Pdf()))
            .GetProperty("versionId").GetGuid();
        using var observer = new DelegatedCalls(fixture.Delivery.Transport);
        var client = purchase.Payer.Client;
        var documents = InvoiceDownloadTests.DocumentsPath(purchase.Quote);

        await StepAsync(observer, "documents", () => client.GetAsync(documents));
        await StepAsync(observer, "document content", () => client.GetAsync($"{documents}/{first:D}/content"));
        await StepAsync(observer, "document content unknown", () => client.GetAsync($"{documents}/{Guid.NewGuid():D}/content"));

        var bytes = InvoiceCorrectionTests.DistinctPdf("Corrected invoice v2");
        var metadata = InvoiceCorrectionTests.SupersedeMetadata(bytes, "fixture-invoice-v2.pdf",
            InvoiceCorrectionTests.SecondIssuer, InvoiceCorrectionTests.SecondReference, InvoiceAttachmentTests.IssueDate,
            InvoiceCorrectionTests.SecondReason);
        var preview = await InvoiceCorrectionTests.PreviewSupersedeAsync(billing, adminPath, first, metadata);
        await InvoiceCorrectionTests.SupersedeAsync(billing, adminPath, first, metadata,
            InvoiceCorrectionTests.Digest(preview), bytes);

        await StepAsync(observer, "documents after correction", () => client.GetAsync(documents));
        await StepAsync(observer, "documents before version 2", () => client.GetAsync($"{documents}/before/2"));
    }
}
