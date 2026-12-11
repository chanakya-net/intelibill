using System.Net.Http.Headers;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ProviderPaymentsContractTests
{
    [Fact]
    public async Task Billing_document_routes_answer_billing_as_recorded()
    {
        var goldens = recorded.BillingDocuments;
        await using var fixture = await InvoiceAttachmentTests.StartAsync(database);
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        using var billing = await InvoiceAttachmentTests.SignInBillingAsync(fixture);
        var path = InvoiceAttachmentTests.Path(purchase.Quote);
        var bytes = InvoiceAttachmentTests.Pdf();
        var metadata = InvoiceAttachmentTests.Metadata(bytes);

        await MatchAsync(goldens, "list before upload", await billing.SendAsync(HttpMethod.Get, path));
        var previewed = await ComplimentaryGrantFixture.PostAsync(billing, path + "/preview", metadata);
        var digest = (await ReadAsync(previewed)).GetProperty("previewDigest").GetString()!;
        await MatchAsync(goldens, "upload preview", previewed);
        var key = Guid.NewGuid();
        var command = InvoiceCorrectionTests.SupersedeCommand(metadata, digest, key);
        await MatchAsync(goldens, "uploaded", await UploadAsync(billing, path, command, bytes));
        await MatchAsync(goldens, "upload replay", await UploadAsync(billing, path, command, bytes));
        await MatchAsync(goldens, "upload part not a pdf", await UploadAsync(billing, path, command, bytes, "text/html"));
        await MatchAsync(goldens, "upload not multipart", await ComplimentaryGrantFixture.PostAsync(billing, path, command));
        await MatchAsync(goldens, "upload recovered", await billing.SendAsync(HttpMethod.Get, $"{path}/operations/{key:D}"));
        await MatchAsync(goldens, "upload unknown operation",
            await billing.SendAsync(HttpMethod.Get, $"{path}/operations/{Guid.NewGuid():D}"));

        var first = (await ReadAsync(await billing.SendAsync(HttpMethod.Get, path))).GetProperty("documents")[0]
            .GetProperty("versionId").GetGuid();
        await MatchSupersessionAsync(goldens, billing, path, first);
        await MatchAsync(goldens, "list after correction", await billing.SendAsync(HttpMethod.Get, path));
        await MatchAsync(goldens, "list before version 2", await billing.SendAsync(HttpMethod.Get, $"{path}/before/2"));
        await MatchAsync(goldens, "list before version 1", await billing.SendAsync(HttpMethod.Get, $"{path}/before/1"));
    }

    private static async Task MatchSupersessionAsync(ScenarioGoldens goldens, SessionRefreshCookieBrowser billing,
        string path, Guid predecessor)
    {
        var bytes = InvoiceCorrectionTests.DistinctPdf("Corrected invoice v2");
        var metadata = InvoiceCorrectionTests.SupersedeMetadata(bytes, "fixture-invoice-v2.pdf",
            InvoiceCorrectionTests.SecondIssuer, InvoiceCorrectionTests.SecondReference, InvoiceAttachmentTests.IssueDate,
            InvoiceCorrectionTests.SecondReason);
        var previewed = await ComplimentaryGrantFixture.PostAsync(billing, $"{path}/{predecessor:D}/supersede/preview", metadata);
        var digest = (await ReadAsync(previewed)).GetProperty("previewDigest").GetString()!;
        await MatchAsync(goldens, "supersede preview", previewed);
        var command = InvoiceCorrectionTests.SupersedeCommand(metadata, digest);
        await MatchAsync(goldens, "superseded",
            await InvoiceCorrectionTests.SendSupersedeAsync(billing, path, predecessor, command, bytes));
        await MatchAsync(goldens, "supersede replay",
            await InvoiceCorrectionTests.SendSupersedeAsync(billing, path, predecessor, command, bytes));
        await MatchAsync(goldens, "supersede stale predecessor",
            await ComplimentaryGrantFixture.PostAsync(billing, $"{path}/{predecessor:D}/supersede/preview", metadata));
    }

    private static async Task<HttpResponseMessage> UploadAsync(SessionRefreshCookieBrowser billing, string path,
        object command, byte[] bytes, string mediaType = "application/pdf")
    {
        using var form = new MultipartFormDataContent();
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        form.Add(JsonContent.Create(command), "command");
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        var content = new ByteArrayContent(bytes);
#pragma warning restore CA2000
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        form.Add(content, "content", "fixture-invoice.pdf");
        return await billing.SendAsync(HttpMethod.Post, path, form, await CatalogueAdminFixture.ProofAsync(billing));
    }
}
