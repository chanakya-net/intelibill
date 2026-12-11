using Intelibill.Application.Common.Licensing;
using System.Globalization;
using Intelibill.Application.Features.Expiry;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

[LicenceAction(LicenceAction.Recovery)]
internal sealed class OfflineSalePoster(
    ISaleLineValidator saleLineValidator,
    OfflineSaleCustomerReviewer customerReviewer,
    OfflineSaleStockAndDuePoster stockAndDuePoster,
    OfflineSaleIssuingContextReader issuingContextReader,
    IPostingPeriodPolicy postingPeriodPolicy,
    OfflineSaleTillSettler tillSettler,
    IExpiryPolicyFence expiryFence,
    IOfflineExpiryAuthority expiryAuthority,
    IShopLicenceFence licenceFence,
    IOfflineLicenceHistoryAuthority licenceHistory) : IOfflineSalePoster
{
    public ErrorOr<Success> CheckStructure(OfflineSaleSyncCommand sale)
    {
        if (sale.Items is null || sale.Items.Count == 0)
        {
            return Errors.Sale.ItemsRequired;
        }

        if (sale.PaidAmount < 0)
        {
            return Errors.Sale.PaidAmountInvalid;
        }

        if (sale.DueAmount < 0)
        {
            return Errors.Sale.DueAmountInvalid;
        }

        if (sale.TotalAmount < 0)
        {
            return Errors.Sale.TotalAmountInvalid;
        }

        if (sale.TotalTaxAmount < 0)
        {
            return Errors.Sale.TotalTaxAmountInvalid;
        }

        if (sale.SubtotalBeforeDiscount < 0)
        {
            return Errors.Sale.SubtotalBeforeDiscountInvalid;
        }

        if (sale.TotalBeforeDiscount < 0)
        {
            return Errors.Sale.TotalBeforeDiscountInvalid;
        }

        if (sale.TotalDiscountAmount < 0)
        {
            return Errors.Sale.TotalDiscountAmountInvalid;
        }

        if (sale.PaymentMethod == PaymentMethod.Credit && sale.DueAmount <= 0)
        {
            return Errors.Sale.CreditRequiresDueAmount;
        }

        if (sale.DueAmount > 0 && !sale.CustomerId.HasValue && string.IsNullOrWhiteSpace(sale.CustomerPhone))
        {
            return Errors.Sale.CustomerIdentityRequiredForDue;
        }

        if (!AmountsMatch(sale.PaidAmount, sale.DueAmount, sale.TotalAmount))
        {
            return Errors.Sale.PaidAndDueAmountMismatch;
        }

        return CheckLineStructure(sale.Items);
    }

    private static ErrorOr<Success> CheckLineStructure(IReadOnlyList<OfflineSaleSyncLineCommand> lines)
    {
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line.Barcode))
            {
                return Errors.Sale.BarcodeRequired;
            }

            if (string.IsNullOrWhiteSpace(line.ItemName))
            {
                return Errors.Sale.ItemNameRequired;
            }

            if (!line.IsServiceLine && string.IsNullOrWhiteSpace(line.BatchNumber))
            {
                return Errors.Sale.BatchNumberRequired;
            }

            if (!line.IsServiceLine && line.InventoryBatchId == Guid.Empty)
            {
                return Errors.Sale.InventoryBatchIdRequired;
            }

            if (line.IsServiceLine && !line.ServiceId.HasValue)
            {
                return Errors.Sale.ServiceIdRequired;
            }

            if (line.Quantity <= 0)
            {
                return Errors.Sale.OfflineLineQuantityMustBePositive;
            }

            if (OfflineSaleSyncHelpers.HasNegativeOfflineLineAmounts(line))
            {
                return Errors.Sale.OfflineLineAmountsInvalid;
            }
        }

        return Result.Success;
    }

    public async Task<OfflineSalePostingOutcome> StageAsync(OfflineSalePostingRequest request, CancellationToken cancellationToken)
    {
        var sale = request.Sale;
        if (sale.FrozenReceipt is not null && request.Lease?.SellerProfile?.Seller.TaxRegime != TaxRegime.Unregistered)
        {
            return new OfflineSalePostingOutcome.Rejected(Errors.Sale.FrozenReceiptRequiresUnregisteredLease);
        }

        var structure = CheckStructure(sale);
        if (structure.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(structure.FirstError);
        }

        var shopId = request.ShopId;

        var issuing = await issuingContextReader.ReadAsync(request, cancellationToken);
        if (issuing.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(issuing.FirstError);
        }

        var businessDay = issuing.Value.BusinessDay;

        var licence = await EnterLicenceAsync(request, cancellationToken);
        if (licence.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(licence.FirstError);
        }

        var licenceLease = licence.Value;
        var initialDecision = licenceLease.CurrentDecision();
        if (await licenceHistory.EvaluateAsync(licenceLease, request, cancellationToken) is { } held)
        {
            return held;
        }

        // After the licence fence: the claimed business date's month must be open. A closed month
        // holds the invoice for review (it was issued offline and cannot simply be refused); a busy
        // fence is retryable, so the device resends.
        var period = await postingPeriodPolicy.AuthorizeForWriteAsync(shopId, businessDay.Date, cancellationToken);
        if (period.IsError)
        {
            return ClassifyPeriodFailure(period.FirstError);
        }

        var expiryLock = await expiryFence.AcquireAsync(shopId, false, cancellationToken);
        if (expiryLock.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(expiryLock.FirstError);
        }

        var expiry = await expiryAuthority.ValidateFrozenAsync(shopId, sale, request.Now, cancellationToken);
        if (expiry.IsError)
        {
            return ClassifyExpiryFailure(expiry.FirstError);
        }

        var till = await tillSettler.LockAndPrepareTillAsync(request, businessDay.Date, cancellationToken);
        if (till.IsError)
        {
            return ClassifyTillFailure(till.FirstError);
        }

        var authority = new OfflineInvoiceAuthority(issuing.Value, period.Value, expiry.Value, till.Value);
        var staged = await ReviewCustomerAndStageInvoiceAsync(request, authority, cancellationToken);
        if (staged is not OfflineSalePostingOutcome.Staged)
        {
            return staged;
        }

        if (licenceLease.CurrentDecision() != initialDecision &&
            await licenceHistory.EvaluateAsync(licenceLease, request, cancellationToken) is { } changed)
        {
            return changed;
        }

        return staged;
    }

    private async Task<OfflineSalePostingOutcome> ReviewCustomerAndStageInvoiceAsync(
        OfflineSalePostingRequest request,
        OfflineInvoiceAuthority authority,
        CancellationToken cancellationToken)
    {
        var sale = request.Sale;
        var invoiceNumber = (sale.InvoiceNumber ?? string.Empty).Trim();

        var warnings = new List<string>();
        var pendingIssues = new List<ReconciliationIssue>();
        var customerRes = await customerReviewer.ResolveCustomerAsync(request, warnings, pendingIssues, cancellationToken);
        if (customerRes.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(customerRes.FirstError);
        }

        var resolvedCust = customerRes.Value;

        // The bill was already issued offline, so it is never refused for credit here: a due the
        // customer's policy would refuse online posts with a review case instead. Offline devices
        // cannot see other devices' due, so the limit is not a guarantee across devices.
        if (sale.DueAmount > 0m && resolvedCust is { IsActive: true } && !request.CreditReviewed)
        {
            await customerReviewer.ReviewCustomerCreditAsync(request, resolvedCust, warnings, pendingIssues, cancellationToken);
        }

        var (lineCmds, lineByKey) = BuildLineCommands(sale.Items);

        // Frozen amounts must reconcile with their own inputs before anything is posted; catalog variance is reported separately below.
        if (OfflineSaleSyncHelpers.CheckArithmetic(sale) is { } arithmeticHold)
        {
            return arithmeticHold;
        }

        var validation = await ValidateLinesAsync(request, lineCmds, lineByKey, warnings, pendingIssues, cancellationToken);
        if (validation.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(validation.FirstError);
        }

        var vLines = validation.Value.Lines;

        var saleItems = OfflineInvoiceBuilder.BuildSaleItems(request.ShopId, vLines, lineByKey);
        if (saleItems.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(saleItems.FirstError);
        }

        var consumption = OfflineInvoiceBuilder.PlanStockConsumption(request, vLines, warnings, pendingIssues);
        var saleEntity = OfflineInvoiceBuilder.CreateSale(
            request, invoiceNumber, authority.Issuing.BusinessDay, resolvedCust, saleItems.Value, warnings);

        saleEntity.AttachExpiryDecisions(authority.Expiry);
        saleEntity.ApplyCreditTerms(resolvedCust?.CreditTermsDays);
        OfflineInvoiceBuilder.AttachDocument(
            request, authority, saleEntity, resolvedCust, vLines, pendingIssues);

        // Built before anything is staged so a refused entry leaves the unit of work untouched.
        var ledger = OfflineInvoiceBuilder.CreateDueEntry(saleEntity, request.RecordedByUserId);
        if (ledger.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(ledger.FirstError);
        }

        var settlement = await tillSettler.StageTillAsync(request, saleEntity, authority.Till, cancellationToken);
        if (settlement.IsError)
        {
            return new OfflineSalePostingOutcome.Rejected(settlement.FirstError);
        }

        await stockAndDuePoster.StageSaleStockAndDueAsync(
            request,
            new StagedInvoice(vLines, consumption, invoiceNumber, saleEntity, pendingIssues, ledger.Value),
            cancellationToken);

        return new OfflineSalePostingOutcome.Staged(saleEntity, warnings);
    }

    private async Task<ErrorOr<ShopLicenceLease>> EnterLicenceAsync(
        OfflineSalePostingRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExistingLicence is { } existingLicence)
        {
            return existingLicence;
        }

        return await licenceFence.EnterAsync(request.ShopId, LicenceAction.Recovery, cancellationToken);
    }

    private static OfflineSalePostingOutcome ClassifyPeriodFailure(Error periodError)
    {
        if (periodError.Code == Errors.PostingPeriod.ClosedCode)
        {
            return new OfflineSalePostingOutcome.Held(
                ReconciliationIssueType.ClosedPeriodReview,
                periodError,
                periodError.Description,
                []);
        }

        return new OfflineSalePostingOutcome.Rejected(periodError);
    }

    private static OfflineSalePostingOutcome ClassifyExpiryFailure(Error expiryError) =>
        expiryError.Code == OfflineExpiryAuthority.ReviewRequired.Code
            ? new OfflineSalePostingOutcome.Held(ReconciliationIssueType.ExpiryReview, expiryError, expiryError.Description, [])
            : new OfflineSalePostingOutcome.Rejected(expiryError);

    private static OfflineSalePostingOutcome ClassifyTillFailure(Error tillError) =>
        tillError.Code == Errors.Till.Busy.Code
            ? new OfflineSalePostingOutcome.Rejected(tillError)
            : new OfflineSalePostingOutcome.Held(ReconciliationIssueType.TillReview, tillError, tillError.Description, []);

    private static (List<RecordSaleItemCommand> LineCmds, Dictionary<string, OfflineSaleSyncLineCommand> LineByKey)
        BuildLineCommands(IReadOnlyList<OfflineSaleSyncLineCommand> items)
    {
        var lineCmds = new List<RecordSaleItemCommand>(items.Count);
        var lineByKey = new Dictionary<string, OfflineSaleSyncLineCommand>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var line = items[i];
            var key = i.ToString(CultureInfo.InvariantCulture);
            lineByKey.Add(key, line);
            var lineType = line.IsServiceLine ? SaleLineType.Service : SaleLineType.Goods;
            lineCmds.Add(new RecordSaleItemCommand(
                line.Barcode,
                line.BatchNumber,
                line.ItemName,
                line.Quantity,
                line.CostPrice,
                line.SalesPrice,
                line.Mrp,
                line.TaxRatePercent,
                line.IsPriceIncludingTax,
                line.InventoryBatchId,
                null,
                key,
                line.HsnCode,
                lineType,
                line.ServiceId));
        }

        return (lineCmds, lineByKey);
    }

    /// <summary>Validates the lines against the catalog and records every variance they show.</summary>
    private async Task<ErrorOr<SaleLineValidationResult>> ValidateLinesAsync(
        OfflineSalePostingRequest request,
        List<RecordSaleItemCommand> lineCmds,
        Dictionary<string, OfflineSaleSyncLineCommand> lineByKey,
        List<string> warnings,
        List<ReconciliationIssue> pendingIssues,
        CancellationToken cancellationToken)
    {
        var warnCountBefore = warnings.Count;
        var mode = request.Sale.FrozenReceipt is not null && request.Lease?.SellerProfile is { } frozen
            ? SalesGstPolicy.From(frozen.Seller.TaxRegime)
            : SalesGstMode.Undeclared;
        var validation = await saleLineValidator.ValidateLinesAsync(request.ShopId, lineCmds, warnings, cancellationToken, true, mode);
        if (validation.IsError)
        {
            return validation;
        }

        AddLineVarianceIssues(request, validation.Value.Lines, lineByKey, warnCountBefore, warnings, pendingIssues);
        if (mode != SalesGstMode.NoGst)
        {
            SaleLineHsn.AddOfflineMismatchWarnings(validation.Value.Lines, warnings);
        }

        return validation;
    }

    private static void AddLineVarianceIssues(
        OfflineSalePostingRequest request,
        IReadOnlyList<ValidatedSaleLine> vLines,
        Dictionary<string, OfflineSaleSyncLineCommand> lineByKey,
        int warnCountBefore,
        List<string> warnings,
        List<ReconciliationIssue> pendingIssues)
    {
        OfflineSaleSyncHelpers.AddValidationVarianceIssues(
            request,
            warnings.Skip(warnCountBefore),
            pendingIssues);
        OfflineSaleSyncHelpers.AddEconomicVarianceWarnings(
            request,
            vLines,
            lineByKey,
            warnings,
            pendingIssues);
        OfflineSaleSyncHelpers.AddPricingVarianceWarnings(
            request,
            vLines,
            lineByKey,
            warnings,
            pendingIssues);
        OfflineSaleSyncHelpers.AddDiscountVarianceWarnings(
            request,
            request.Sale,
            lineByKey.Values,
            request.ActiveDiscountRulesById,
            warnings,
            pendingIssues);
    }

    private static bool AmountsMatch(decimal paid, decimal due, decimal total) =>
        decimal.Round(paid + due, 2, MidpointRounding.AwayFromZero) == decimal.Round(total, 2, MidpointRounding.AwayFromZero);
}
