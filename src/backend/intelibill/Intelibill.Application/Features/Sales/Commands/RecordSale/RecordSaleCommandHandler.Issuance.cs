using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Customers.Services;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Application.Features.Tills;

using CustomerCreditCheck = Intelibill.Application.Features.Sales.Commands.RecordSale.SaleCreditDecider.CustomerCreditCheck;
using SalePostingContext = Intelibill.Application.Features.Sales.Commands.RecordSale.SalePostingContextReader.SalePostingContext;

namespace Intelibill.Application.Features.Sales.Commands.RecordSale;

public sealed partial class RecordSaleCommandHandler
{
    private sealed record SaleBuyer(
        Customer? Customer,
        string? NormalizedCustomerPhone,
        IReadOnlyList<CreditNoteRedemptionCommand> CreditNoteRedemptions,
        decimal CreditNoteAppliedAmount);

    /// <summary>Returns the acquisition result itself, so a disabled till still reads as a null session.</summary>
    private async Task<ErrorOr<TillSession?>> AcquireTillAndValidateTenderAsync(
        RecordSaleCommand command,
        DateOnly businessDate,
        CancellationToken cancellationToken)
    {
        // Acquisition is local to this transaction. Every new attempt reacquires/reloads; never
        // reuse the posting service's cached tracked session after commit or rollback.
        var tillOrError = await tillPosting.AcquireAsync(
            command.ShopId,
            command.ActorUserId,
            command.Till,
            businessDate,
            cancellationToken);
        if (tillOrError.IsError)
        {
            return tillOrError.Errors;
        }

        var tillSession = tillOrError.Value;
        if (tillSession is null && command.TenderLines is not null)
        {
            return Errors.Till.Disabled;
        }

        if (tillSession is not null)
        {
            var tenderCheck = SaleTenderPolicy.Validate(command.PaymentMethod, command.PaidAmount, command.TenderLines);
            if (tenderCheck.IsError)
            {
                return tenderCheck.Errors;
            }
        }

        return tillOrError;
    }

    private async Task<ErrorOr<SaleBuyer>> ResolveBuyerAsync(
        RecordSaleCommand command,
        CancellationToken cancellationToken)
    {
        var normalizedCustomerPhone = string.IsNullOrWhiteSpace(command.CustomerPhone) ? null : command.CustomerPhone.Trim();
        var resolvedCustomerOrError = await customerResolver.ResolveAsync(
            command.ShopId,
            command.CustomerId,
            command.CustomerPhone,
            command.DueAmount > 0,
            command.PaymentMethod,
            cancellationToken);
        if (resolvedCustomerOrError.IsError)
        {
            return resolvedCustomerOrError.Errors;
        }

        var resolvedCustomer = resolvedCustomerOrError.Value;
        var creditNoteRedemptions = command.CreditNoteRedemptions ?? [];
        if (command.CreditNoteAppliedAmount > 0m && creditNoteRedemptions.Count == 0)
        {
            return Errors.Sale.CreditNoteRedemptionsSplitMismatch;
        }

        var requestedCreditNoteAppliedAmount = command.CreditNoteAppliedAmount;
        var creditNoteAppliedAmount = creditNoteRedemptions.Count > 0
            ? creditNoteRedemptions.Sum(redemption => redemption.Amount)
            : requestedCreditNoteAppliedAmount;
        if (requestedCreditNoteAppliedAmount > 0m && creditNoteAppliedAmount != requestedCreditNoteAppliedAmount)
        {
            return Errors.Sale.CreditNoteRedemptionsSplitMismatch;
        }

        return new SaleBuyer(resolvedCustomer, normalizedCustomerPhone, creditNoteRedemptions, creditNoteAppliedAmount);
    }

    /// <summary>Records the sale aggregate and freezes its expiry evidence, invoice document and credit terms.</summary>
    private static ErrorOr<Sale> IssueSale(
        SaleRequest request,
        SaleAuthority authority,
        QuotedSale quote,
        string invoiceNumber,
        CustomerCreditCheck? creditCheck)
    {
        var command = request.Command;
        var context = authority.Context;
        var gstReporting = authority.Period?.Gst ?? GstReporting.Natural(context.BusinessDay.Date);
        var pricing = quote.Pricing;
        var buyer = quote.Buyer;
        var resolvedCustomer = buyer.Customer;
        var saleOrError = Sale.Record(
            command.ShopId,
            command.ActorUserId,
            request.Key,
            request.Hash,
            invoiceNumber,
            quote.Inputs,
            resolvedCustomer?.Id ?? command.CustomerId,
            resolvedCustomer?.Name ?? command.CustomerName,
            resolvedCustomer?.PhoneNumber ?? buyer.NormalizedCustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            context.SoldAt,
            context.BusinessDay,
            pricing.ConfiguredSaleRule?.RuleId,
            pricing.ConfiguredSaleRule?.RuleType,
            pricing.ConfiguredSaleRule?.Percentage,
            pricing.ConfiguredSaleRule?.ThresholdAmount,
            quote.Discount.Type,
            quote.Discount.Value,
            request.Warnings,
            buyer.CreditNoteAppliedAmount);
        if (saleOrError.IsError)
        {
            return saleOrError.Errors;
        }

        var sale = saleOrError.Value;
        sale.AttachExpiryDecisions(quote.Lines.ExpiryDecisions);
        var document = AttachDocument(command, context, quote, sale, gstReporting);
        if (document.IsError)
        {
            return document.Errors;
        }

        if (creditCheck is not null)
        {
            sale.ApplyCreditTerms(creditCheck.CreditTermsDays);
            if (creditCheck.Decision is { Kind: CreditDecisionKind.Overridden, Override: { } approved })
            {
                sale.RecordCreditOverride(
                    approved.Reason,
                    command.ActorUserId,
                    approved.ObservedExposure,
                    creditCheck.Decision.CreditLimit);
            }
        }

        return sale;
    }

    private static ErrorOr<Success> AttachDocument(
        RecordSaleCommand command,
        SalePostingContext context,
        QuotedSale quote,
        Sale sale,
        GstReporting gstReporting)
    {
        var issueContext = new InvoiceIssueContext(
            context.SellerProfile,
            quote.Buyer.Customer,
            command.PlaceOfSupplyStateCode,
            context.SoldAt,
            context.FiscalYear,
            ValidatedSaleLines.DocumentUnitsOf(quote.Lines.ValidatedLines),
            context.BusinessDay.Date,
            ValidatedSaleLines.SupplyClassesOf(quote.Lines.ValidatedLines));
        var documentOrError = InvoiceDocumentBuilder.Build(issueContext, sale);
        if (documentOrError.IsError)
        {
            return documentOrError.Errors;
        }

        var document = documentOrError.Value;
        sale.AttachInvoiceDocument(document, gstReporting.For(document.Buyer.IsRegistered));
        return Result.Success;
    }

    private async Task<ErrorOr<Success>> AppendTillSettlementAsync(
        RecordSaleCommand command,
        TillSession? tillSession,
        Sale sale,
        string normalizedIdempotencyKey,
        CancellationToken cancellationToken)
    {
        if (tillSession is not null)
        {
            var evidence = sale.AttachTillSettlement(tillSession.Id, command.Till?.OverrideReason, command.TenderLines ?? []);
            if (evidence.IsError)
            {
                return evidence.Errors;
            }

            var source = new TillSourcePosting(
                TillMovementSource.OnlineSale,
                sale.Id,
                "sale",
                sale.TenderLines!,
                1m,
                sale.SoldAt,
                normalizedIdempotencyKey,
                null,
                StoreCreditRedeemed: sale.CreditNoteAppliedAmount,
                ReceivableChange: sale.DueAmount);
            var appended = await tillPosting.AppendAsync(tillSession, source, command.ActorUserId, cancellationToken);
            if (appended.IsError)
            {
                return appended.Errors;
            }
        }

        return Result.Success;
    }

    private bool IsCreditNoteConcurrencyConflict(
        RecordSaleCommand command,
        Exception exception)
    {
        if (command.CreditNoteRedemptions is not { Count: > 0 })
        {
            return false;
        }

        var entities = unitOfWork.ConflictedEntities(exception);
        return entities.Count == 0 || entities.Any(entity => entity is CreditNote);
    }
}
