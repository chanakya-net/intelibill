using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Expiry;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Application.Features.Tills;

using CustomerCreditCheck = Intelibill.Application.Features.Sales.Commands.RecordSale.SaleCreditDecider.CustomerCreditCheck;
using SalePostingContext = Intelibill.Application.Features.Sales.Commands.RecordSale.SalePostingContextReader.SalePostingContext;
using ValidatedSaleItems = Intelibill.Application.Features.Sales.Commands.RecordSale.SaleLinePricer.ValidatedSaleItems;

namespace Intelibill.Application.Features.Sales.Commands.RecordSale;

public sealed partial class RecordSaleCommandHandler
{
    private readonly ICustomerResolver customerResolver;
    private readonly ISaleRepository saleRepository;
    private readonly SaleDtoBuilder saleDtoBuilder;
    private readonly IInvoiceNumberAllocator invoiceNumberAllocator;
    private readonly IUnitOfWork unitOfWork;
    private readonly IPostingPeriodPolicy postingPeriodPolicy;
    private readonly ITillPostingService tillPosting;
    private readonly IExpiryPolicyFence expiryFence;
    private readonly IShopLicenceFence licenceFence;
    private readonly ILiveSessionAuthority sessionAuthority;
    private readonly SaleReplayReader replayReader;
    private readonly SalePostingContextReader postingContextReader;
    private readonly SaleLinePricer saleLinePricer;
    private readonly SaleCreditDecider creditDecider;
    private readonly SaleCreditNoteRedeemer creditNoteRedeemer;
    private readonly SaleStockAndDuePoster stockAndDuePoster;

#pragma warning disable IB1004 // Keep constructor binding and parameter order intact.
    public RecordSaleCommandHandler(
        ICustomerResolver customerResolver,
        ISaleRepository saleRepository,
        SaleDtoBuilder saleDtoBuilder,
        IInvoiceNumberAllocator invoiceNumberAllocator,
        IUnitOfWork unitOfWork,
        IPostingPeriodPolicy postingPeriodPolicy,
        ITillPostingService tillPosting,
        IExpiryPolicyFence expiryFence,
        IShopLicenceFence licenceFence,
        ILiveSessionAuthority sessionAuthority,
        SaleReplayReader replayReader,
        SalePostingContextReader postingContextReader,
        SaleLinePricer saleLinePricer,
        SaleCreditDecider creditDecider,
        SaleCreditNoteRedeemer creditNoteRedeemer,
        SaleStockAndDuePoster stockAndDuePoster)
#pragma warning restore IB1004
    {
        this.customerResolver = customerResolver;
        this.saleRepository = saleRepository;
        this.saleDtoBuilder = saleDtoBuilder;
        this.invoiceNumberAllocator = invoiceNumberAllocator;
        this.unitOfWork = unitOfWork;
        this.postingPeriodPolicy = postingPeriodPolicy;
        this.tillPosting = tillPosting;
        this.expiryFence = expiryFence;
        this.licenceFence = licenceFence;
        this.sessionAuthority = sessionAuthority;
        this.replayReader = replayReader;
        this.postingContextReader = postingContextReader;
        this.saleLinePricer = saleLinePricer;
        this.creditDecider = creditDecider;
        this.creditNoteRedeemer = creditNoteRedeemer;
        this.stockAndDuePoster = stockAndDuePoster;
    }

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<ErrorOr<SaleDto>> HandleAsync(RecordSaleCommand command, CancellationToken cancellationToken)
    {
        // A saved outcome is recoverable after close/disablement, but never after losing shop authority.
        if (command.ShopId == Guid.Empty || !await sessionAuthority.IsValidAsync(command.Session, cancellationToken))
        {
            return Errors.Auth.SessionInvalidated;
        }

        var warnings = new List<string>();
        var normalizedIdempotencyKey = command.IdempotencyKey.Trim();
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

        var existing = await replayReader.TryGetReplayForIdempotentSaleAsync(
            command, normalizedIdempotencyKey, requestHash, cancellationToken);
        if (existing.HasValue)
        {
            return existing.Value;
        }

        var request = new SaleRequest(command, normalizedIdempotencyKey, requestHash, warnings);
        return await PostAsync(request, cancellationToken);
    }
#pragma warning restore CA1062

    private sealed record SaleRequest(
        RecordSaleCommand Command,
        string Key,
        string Hash,
        List<string> Warnings);

    private sealed record SaleAuthority(SalePostingContext Context, PostingPeriodLease? Period, TillSession? Till);

    private sealed record QuotedSale(
        ValidatedSaleItems Lines,
        SalePricingCalculationResult Pricing,
        InstantDiscount Discount,
        SaleBuyer Buyer,
        List<SaleLineInput> Inputs);

    private abstract record PostingOutcome;
    private sealed record RefusalOrReplay(ErrorOr<SaleDto> Result) : PostingOutcome;
    private sealed record PendingSale(
        Sale Sale,
        IReadOnlyList<SaleCreditNoteRedemptionSummaryDto> Redemptions) : PostingOutcome;

    private async Task<ErrorOr<SaleDto>> PostAsync(SaleRequest request, CancellationToken cancellationToken)
    {
        var command = request.Command;
        var transactionStarted = false;
        var transactionCommitted = false;
        var transactionRolledBack = false;

        try
        {
            // The number is taken inside the posting transaction: the series row stays locked until
            // the sale commits, and any refusal below rolls the counter back with everything else.
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            transactionStarted = true;
            var committed = await LockKeyAndCheckReplayAsync(request, cancellationToken);
            if (committed.HasValue)
            {
                return committed.Value;
            }

            var authority = await LockLicenceShopPeriodExpiryAndTillAsync(command, cancellationToken);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            var quote = await PrepareQuoteAsync(request, authority.Value.Context, cancellationToken);
            if (quote.IsError)
            {
                return quote.Errors;
            }

            var outcome = await LockCustomerAndIssueAsync(request, authority.Value, quote.Value, cancellationToken);
            if (outcome is not PendingSale pending)
            {
                return ((RefusalOrReplay)outcome).Result;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            transactionCommitted = true;

            return saleDtoBuilder.BuildSaleDto(
                pending.Sale, quote.Value.Lines.ItemById, pending.Sale.Warnings, pending.Redemptions);
        }
        catch (Exception exception) when (unitOfWork.IsConcurrencyConflict(
            exception) && IsCreditNoteConcurrencyConflict(command, exception))
        {
            return Errors.Sale.CreditNoteRedemptionConflict;
        }
        catch (Exception exception) when (unitOfWork.IsWriteFailure(exception))
        {
            if (transactionStarted && !transactionCommitted)
            {
                await unitOfWork.RollbackTransactionAsync(cancellationToken);
                transactionRolledBack = true;
            }

            var replayResult = await replayReader.TryGetReplayForIdempotentSaleAsync(
                command,
                request.Key,
                request.Hash,
                cancellationToken);

            if (replayResult.HasValue)
            {
                return replayResult.Value;
            }

            throw;
        }
        finally
        {
            if (transactionStarted && !transactionCommitted && !transactionRolledBack)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private async Task<ErrorOr<SaleAuthority>> LockLicenceShopPeriodExpiryAndTillAsync(
        RecordSaleCommand command,
        CancellationToken cancellationToken)
    {
        // Lock order: idempotency key -> licence fence -> shop profile (FOR SHARE) -> posting period -> expiry -> till
        // -> customer -> sequence.
        if (await licenceFence.ReadTradingDenialAsync(command.ShopId, cancellationToken) is { } denied)
        {
            return denied;
        }

        var contextOrError = await postingContextReader.LockShopAndCapturePostingContextAsync(command, cancellationToken);
        if (contextOrError.IsError)
        {
            return contextOrError.Errors;
        }

        var context = contextOrError.Value;

        // A closed month refuses posting before a credit lock or invoice number is taken.
        // The period's shared lock is held until commit.
        var periodOrError = await postingPeriodPolicy.AuthorizeForWriteAsync(
            command.ShopId,
            context.BusinessDay.Date,
            cancellationToken);
        if (periodOrError.IsError)
        {
            return periodOrError.Errors;
        }

        var expiryLock = await expiryFence.AcquireAsync(command.ShopId, false, cancellationToken);
        if (expiryLock.IsError)
        {
            return expiryLock.Errors;
        }

        var tillOrError = await AcquireTillAndValidateTenderAsync(command, context.BusinessDay.Date, cancellationToken);
        if (tillOrError.IsError)
        {
            return tillOrError.Errors;
        }

        return new SaleAuthority(context, periodOrError.Value, tillOrError.Value);
    }

    private async Task<ErrorOr<QuotedSale>> PrepareQuoteAsync(
        SaleRequest request,
        SalePostingContext context,
        CancellationToken cancellationToken)
    {
        var command = request.Command;
        var linesOrError = await saleLinePricer.ValidateLinesAndExpiryAsync(
            command, context.BusinessDay.Date, context.SalesGstMode, request.Warnings, cancellationToken);
        if (linesOrError.IsError)
        {
            return linesOrError.Errors;
        }

        var lines = linesOrError.Value;

        if (SaleLineGstReview.Check(context.GstConversionRevision, context.SalesGstMode, lines.ValidatedLines) is { } gstReviewError)
        {
            return gstReviewError;
        }

        var effectiveSaleDiscount = command.SaleDiscount ?? new InstantDiscount(InstantDiscountType.None, 0m);
        var pricingOrError = await saleLinePricer.PriceLinesAsync(
            command,
            context.SoldAt,
            lines.ValidatedLines,
            effectiveSaleDiscount,
            context.SalesGstMode,
            cancellationToken);
        if (pricingOrError.IsError)
        {
            return pricingOrError.Errors;
        }

        var pricing = pricingOrError.Value;

        var buyerOrError = await ResolveBuyerAsync(command, cancellationToken);
        if (buyerOrError.IsError)
        {
            return buyerOrError.Errors;
        }

        var buyer = buyerOrError.Value;

        var saleLineInputs = RecordSaleLineMapping.BuildSaleLineInputs(
            command, lines.ValidatedLines, pricing, context.SalesGstMode);

        return new QuotedSale(lines, pricing, effectiveSaleDiscount, buyer, saleLineInputs);
    }

    private async Task<PostingOutcome> LockCustomerAndIssueAsync(
        SaleRequest request,
        SaleAuthority authority,
        QuotedSale quote,
        CancellationToken cancellationToken)
    {
        var command = request.Command;
        var context = authority.Context;
        var resolvedCustomer = quote.Buyer.Customer;

        // After the period and till locks, the customer is the first business lock: the credit decision is
        // made on the balance and settings committed now, and a second due sale for the same
        // customer waits here until this one commits or rolls back.
        CustomerCreditCheck? creditCheck = null;
        if (command.DueAmount > 0m && resolvedCustomer is not null)
        {
            var creditOrError = await creditDecider.LockCustomerAndDecideCreditAsync(command, resolvedCustomer.Id, cancellationToken);
            if (creditOrError.IsError)
            {
                return new RefusalOrReplay(creditOrError.Errors);
            }

            if (creditOrError.Value.Replay is { } replay)
            {
                return new RefusalOrReplay(replay);
            }

            creditCheck = creditOrError.Value;
        }

        var invoiceNumberOrError = await invoiceNumberAllocator.AllocateAsync(context.Series, cancellationToken);
        if (invoiceNumberOrError.IsError)
        {
            return new RefusalOrReplay(invoiceNumberOrError.Errors);
        }

        var invoiceNumber = invoiceNumberOrError.Value;
        var saleOrError = IssueSale(request, authority, quote, invoiceNumber, creditCheck);
        if (saleOrError.IsError)
        {
            return new RefusalOrReplay(saleOrError.Errors);
        }

        return await LockCreditNotesAndStageSettlementAsync(request, authority, quote, invoiceNumber, saleOrError.Value, cancellationToken);
    }

    private async Task<PostingOutcome> LockCreditNotesAndStageSettlementAsync(
        SaleRequest request,
        SaleAuthority authority,
        QuotedSale quote,
        string invoiceNumber,
        Sale sale,
        CancellationToken cancellationToken)
    {
        var command = request.Command;
        var buyer = quote.Buyer;
        var creditNoteRedemptionsOrError = await creditNoteRedeemer.LockAndRedeemCreditNotesAsync(
            command.ShopId,
            sale.Id,
            buyer.CreditNoteRedemptions,
            buyer.Customer?.Id ?? command.CustomerId,
            command.CreditNoteCustomerMismatchConfirmed,
            cancellationToken);
        if (creditNoteRedemptionsOrError.IsError)
        {
            var replay = await replayReader.ReplayOrRefuseAsync(
                command,
                request.Key,
                request.Hash,
                creditNoteRedemptionsOrError.Errors,
                cancellationToken);
            return new RefusalOrReplay(replay);
        }

        var stockOrError = await stockAndDuePoster.DeductStockAsync(
            command,
            quote.Lines.ValidatedLines,
            invoiceNumber,
            authority.Context.SoldAt,
            cancellationToken);
        if (stockOrError.IsError)
        {
            return new RefusalOrReplay(stockOrError.Errors);
        }

        await saleRepository.AddAsync(sale, cancellationToken);
        var dueOrError = await stockAndDuePoster.PostCustomerDueAsync(command, sale, cancellationToken);
        if (dueOrError.IsError)
        {
            return new RefusalOrReplay(dueOrError.Errors);
        }

        var tillPostingOrError = await AppendTillSettlementAsync(
            command,
            authority.Till,
            sale,
            request.Key,
            cancellationToken);
        if (tillPostingOrError.IsError)
        {
            return new RefusalOrReplay(tillPostingOrError.Errors);
        }

        return new PendingSale(sale, creditNoteRedemptionsOrError.Value);
    }

    private async Task<ErrorOr<SaleDto>?> LockKeyAndCheckReplayAsync(SaleRequest request, CancellationToken cancellationToken)
    {
        var command = request.Command;
        await saleRepository.LockIdempotencyKeyAsync(command.ShopId, command.ActorUserId, request.Key, cancellationToken);
        return await replayReader.RecheckSessionThenReplayAsync(
            command,
            request.Key,
            request.Hash,
            cancellationToken);
    }
}
