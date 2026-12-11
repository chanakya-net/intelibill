using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Payments;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments.Development;

internal sealed partial class DevelopmentPaymentGateway
{

    public async Task<GatewayOutcome> PreflightRefundAsync(RefundRequest request, CancellationToken ct)
    {
        if (!((IPaymentGateway)this).SupportsRefund(request))
        {
            return GatewayOutcome.Unsupported;
        }

        var captured = await InGatewayAsync(
                token => db.SelectScalar(
                () => ((
            from p in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.DevelopmentGatewayPaymentRecord>()
            .AsNoTracking()
            from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.DevelopmentGatewaySessionRecord>()
            .AsNoTracking()
            .Where(s => (p.ProviderOrderReference == s.ProviderOrderReference))
            where ((((((((p.ProviderPaymentReference == request.ProviderPaymentReference)
                && (p.ProviderOrderReference == request.ProviderOrderReference))
                && (s.AccountId == request.Payment!.AccountId))
                && (s.AttemptId == request.Payment.AttemptId))
                && (s.OrderId != null
                && s.OrderId == request.Payment.OrderId))
                && (p.State == "Captured"))
                && (p.Currency == request.Currency))
                && (p.AmountPaise == request.Payment.AmountPaise))
            select 1)).Any())
            .SingleAsync(token),
                ct);
        return captured ? GatewayOutcome.Succeeded : GatewayOutcome.Rejected;
    }

    public async Task<GatewayResult<RefundObservation>> RequestRefundAsync(RefundRequest request, CancellationToken ct)
    {
        if (!((IPaymentGateway)this).SupportsRefund(request))
        {
            return GatewayResult.Unsupported<RefundObservation>();
        }

        var id = "dev_refund_" + Guid.NewGuid().ToString("N");
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        var inserted = await InGatewayAsync(token => db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.development_gateway_refunds
                (reference,receipt,payment_reference,amount_paise,currency,provider_account_id,environment,configuration_version)
            SELECT {id},{request.Receipt},p.provider_payment_reference,{request.AmountPaise},p.currency,
                s.provider_account_id,s.environment,s.configuration_version FROM public.development_gateway_payments p
            JOIN public.development_gateway_sessions s USING(provider_order_reference)
            WHERE p.provider_payment_reference={request.ProviderPaymentReference}
                AND p.provider_order_reference={request.ProviderOrderReference}
                AND s.account_id={request.Payment!.AccountId} AND s.attempt_id
                    ={request.Payment.AttemptId} AND s.order_id={request.Payment.OrderId}
                AND p.state='Captured' AND p.currency={request.Currency} AND p.amount_paise={request.Payment.AmountPaise}
            """, token), ct);
        if (inserted != 1)
        {
            return GatewayResult.Rejected<RefundObservation>();
        }

        var observed = await ReadRefundAsync(request, id, ct);
        return observed is { Control: "Timeout" } ? GatewayResult.Unavailable<RefundObservation>() : ObserveRefund(request, observed);
    }

    public async Task<GatewayResult<RefundObservation>> GetRefundAsync(RefundRequest request, string? reference, CancellationToken ct)
    {
        if (!((IPaymentGateway)this).SupportsRefund(request))
        {
            return GatewayResult.Unsupported<RefundObservation>();
        }

        return ObserveRefund(request, await ReadRefundAsync(request, reference, ct));
    }

    private Task<RefundRow?> ReadRefundAsync(
        RefundRequest request,
        string? reference,
        CancellationToken ct) =>
        InGatewayAsync(
            token => (
        from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.DevelopmentGatewayRefundRecord>()
        .AsNoTracking()
        from p in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.DevelopmentGatewayPaymentRecord>()
        .AsNoTracking()
        .Where(p => (p.ProviderPaymentReference == r.PaymentReference))
        from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.DevelopmentGatewaySessionRecord>()
        .AsNoTracking()
        .Where(s => (p.ProviderOrderReference == s.ProviderOrderReference))
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.DevelopmentRefundControlRecord>()
        .AsNoTracking()
        .Where(c => (c.Receipt == r.Receipt)).DefaultIfEmpty()
        where (((((((((r.Receipt == request.Receipt)
            && (r.PaymentReference == request.ProviderPaymentReference))
            && (s.ProviderOrderReference == request.ProviderOrderReference))
            && (s.AttemptId == request.Payment!.AttemptId))
            && (s.OrderId != null
            && s.OrderId == request.Payment.OrderId))
            && (s.AccountId == request.Payment.AccountId))
            && (p.AmountPaise == request.Payment.AmountPaise))
            && (p.Currency == request.Currency))
            && (((reference == null)
            || (r.Reference == reference))))
        select new RefundRow(
            r.Reference,
            r.Receipt,
            r.PaymentReference,
            (long)r.AmountPaise,
            r.Currency,
            (c.Outcome ?? "Processed"),
            (DateTimeOffset?)c.AvailableAt))
        .SingleOrDefaultAsync(token),
            ct);

    private GatewayResult<RefundObservation> ObserveRefund(RefundRequest request, RefundRow? row)
    {
        if (row is null || row.AmountPaise != request.AmountPaise || row.Currency != request.Currency ||
            row.Control == "Mismatch")
        {
            return GatewayResult.Rejected<RefundObservation>();
        }

        var state = row.Control switch
        {
            "Processed" => ObservedRefundState.Processed,
            "Failed" => ObservedRefundState.Failed,
            "Delayed" when row.AvailableAt <= Now() => ObservedRefundState.Processed,
            _ => ObservedRefundState.Pending,
        };
        return GatewayResult.Success(
            new RefundObservation(Pin, row.Reference, state, row.AmountPaise, row.Currency, row.PaymentReference, row.Receipt));
    }

    private sealed record RefundRow(string Reference, string Receipt, string PaymentReference, long AmountPaise, string Currency,
        string Control, DateTimeOffset? AvailableAt);
}
