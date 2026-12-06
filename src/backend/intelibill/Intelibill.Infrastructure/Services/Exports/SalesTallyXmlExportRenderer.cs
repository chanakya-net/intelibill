using System.Xml.Linq;
using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class SalesTallyXmlExportRenderer(IAccountingVoucherValidator voucherValidator) : ISalesTallyXmlExportRenderer
{
    public Task<ErrorOr<SalesExportResult>> RenderAsync(
        SalesExportDatasetDto dataset,
        TallyExportOptions options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vouchers = BuildVouchers(dataset, cancellationToken, out var errors);

        foreach (var voucher in vouchers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var validation = voucherValidator.Validate(voucher);
            if (validation.IsError)
            {
                errors.AddRange(validation.Errors);
            }
        }

        if (errors.Count > 0)
        {
            return Task.FromResult<ErrorOr<SalesExportResult>>(errors);
        }

        var mastersDocument = BuildMastersDocument(dataset, vouchers, options.CompanyName, cancellationToken);
        var vouchersDocument = BuildVouchersDocument(dataset, vouchers, options.CompanyName, cancellationToken);
        var content = TallyExportPackage.Build(mastersDocument, vouchersDocument, dataset.Metadata.GeneratedAt);

        return Task.FromResult<ErrorOr<SalesExportResult>>(
            new SalesExportResult(content, "application/zip", "sales-export.zip"));
    }

    private static List<AccountingVoucher> BuildVouchers(
        SalesExportDatasetDto dataset,
        CancellationToken cancellationToken,
        out List<Error> errors)
    {
        errors = [];
        var vouchers = new List<AccountingVoucher>();
        var linesByInvoice = dataset.LineItemRows
            .GroupBy(r => r.InvoiceNumber)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var summary in dataset.SummaryRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var voucher = TallyVoucherBuilder.BuildSalesVoucher(
                summary,
                linesByInvoice.GetValueOrDefault(summary.InvoiceNumber, []),
                dataset.TaxBreakup,
                dataset.SummaryRows.Count == 1);

            // A zero-value invoice moves nothing in the books.
            if (voucher.Lines.Count > 0)
            {
                vouchers.Add(voucher);
            }
        }

        foreach (var adjustment in dataset.ReturnAdjustments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A zero refund keeps its stock fact in the other formats; it has nothing to post.
            if (adjustment.HasVoucher)
            {
                vouchers.Add(TallyVoucherBuilder.BuildReturnVoucher(adjustment));
            }
        }

        foreach (var cancellation in dataset.CancellationAdjustments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var voucher = TallyVoucherBuilder.BuildCancellationVoucher(cancellation);
            if (voucher.Lines.Count > 0)
            {
                vouchers.Add(voucher);
            }
        }

        return vouchers;
    }

    private static XDocument BuildMastersDocument(
        SalesExportDatasetDto dataset,
        IReadOnlyList<AccountingVoucher> vouchers,
        string? companyName,
        CancellationToken cancellationToken)
    {
        var messages = new List<XElement>();
        foreach (var ledger in TallyLedgerBuilder.ExtractUniqueLedgers(dataset, vouchers))
        {
            cancellationToken.ThrowIfCancellationRequested();
            messages.Add(TallyLedgerBuilder.BuildTallyMessage(TallyLedgerBuilder.BuildLedgerMaster(ledger)));
        }

        return TallyEnvelopeWriter.Build(
            TallyEnvelopeWriter.AllMastersReportName,
            companyName,
            dataset.Metadata.AccountingExportVersion,
            messages);
    }

    private static XDocument BuildVouchersDocument(
        SalesExportDatasetDto dataset,
        IReadOnlyList<AccountingVoucher> vouchers,
        string? companyName,
        CancellationToken cancellationToken)
    {
        var messages = new List<XElement>();
        foreach (var voucher in vouchers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            messages.Add(TallyLedgerBuilder.BuildTallyMessage(TallyVoucherXmlWriter.ToXml(voucher)));
        }

        return TallyEnvelopeWriter.Build(
            TallyEnvelopeWriter.VouchersReportName,
            companyName,
            dataset.Metadata.AccountingExportVersion,
            messages);
    }
}
