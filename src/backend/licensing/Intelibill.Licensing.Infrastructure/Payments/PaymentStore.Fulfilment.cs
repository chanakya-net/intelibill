using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Globalization;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{

    public Task<string?> FindVerifiedPaymentReferenceAsync(
        Guid attempt,
        CancellationToken ct) =>
        db.Set<VerifiedPaymentRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.AttemptId == attempt)
        .Select(persistedRow => persistedRow.ProviderPaymentReference)
        .SingleOrDefaultAsync(ct);

    public Task RecordVerifiedAsync(
        StoredPaymentAttempt attempt,
        PaymentObservation p,
        DateTimeOffset at,
        CancellationToken ct) =>
        ReferenceInsert.RunAsync(
            db,
            "verified_payments",
            async () =>
    {
        var statementRow = CreateVerifiedPaymentRecordForRecordVerified(attempt, p, at);
        await using var statementWrite = await db.CreateStatementWriteAsync(ct);
        statementWrite.Add(statementRow);
        return await statementWrite.SaveChangesAsync(ct);
    },
            ct);

    /// <summary>
    /// Fulfilment, paid term, frozen facts, shop links, audit and per-shop entitlement snapshots together. The caller
    /// holds the billing-account lock; linking takes each shop's coverage lock. Nothing is published unless every shop
    /// may be covered and the written fulfilment agrees with its order and money source.
    /// </summary>
    public async Task<ErrorOr<Success>> FulfilAsync(PaymentFulfilment f, CancellationToken ct)
    {
        if (f.Fresh is not null)
        {
            await RecordFreshStartAsync(f, ct);
        }

        await SavePaidTermAsync(f, ct);
        if (f.PlanSwitch is { } plan
                && !await RecordSwitchCreditsAsync(f, plan.CreditPaise, ct))
        {
            return Errors.Payment.FulfilmentEvidenceIncomplete;
        }

        if (f.Fresh?.Kind == "TrialConversion"
                && !await RecordTrialConversionsAsync(f, ct))
        {
            return Errors.Payment.FulfilmentTrialChanged;
        }

        var replacement = f.Replacement is { } change ? await ApplyReplacementAsync(f, change.ReplacementId, ct) : null;
        if (!await LinkShopsAsync(f, replacement, ct))
        {
            return Errors.Payment.FulfilmentCoverageInvalid;
        }

        if (f.Attempt is { } attempt)
        {
            await AppendEventAsync(attempt, PaymentEventKinds.OrderFulfilled, null, f.At, ct);
        }

        await db.CheckDeferredConstraintsAsync(ct);
        var evidence = await PaymentFulfilmentEvidenceReader.ReadAsync(db, f.AccountId, f.OrderId, ct);
        if (evidence is null
                || !PaymentFulfilmentCompletenessPolicy.Complete(evidence))
        {
            return Errors.Payment.FulfilmentEvidenceIncomplete;
        }

        await PublishAsync(f, ct);
        return Result.Success;
    }

    private async Task<AppliedCoverageReplacement> ApplyReplacementAsync(PaymentFulfilment f, Guid replacement,
        CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var applied = await db.Database.SqlQuery<AppliedCoverageReplacement>($"""
            UPDATE public.coverage_replacements SET state='Applied',successor_term_id={f.Term.TermId},
                incoming_coverage_from=greatest({f.At},{f.Term.StartsAt},permit_deadline,
                    public.replacement_permit_end(account_id,outgoing_shop_id,outgoing_affiliation_id,{f.At}))
            WHERE account_id={f.AccountId} AND replacement_id={replacement} AND term_id={f.Renewal!.PredecessorTermId}
                AND state='Scheduled' AND revoke_event IS NULL
            RETURNING replacement_id, incoming_shop_id, incoming_affiliation_id, incoming_coverage_from
            """).ToListAsync(ct);
        return applied is [var row] ? row : throw new InvalidOperationException("Replacement no longer matches the verified renewal.");
    }

    private async Task SavePaidTermAsync(PaymentFulfilment f, CancellationToken ct)
    {
        var term = f.Term;
        {
            var statementRow = CreatePaymentFulfilmentRecordForSavePaidTerm(f, term);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await ReferenceInsert.RunAsync(
                db,
                "subscription_coverage_terms",
                async () =>
        {
            var statementRow = CreateSubscriptionCoverageTermRecordForSavePaidTerm(term, f);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        var anchor = term.AnchorLocal.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.subscription_term_facts (term_id, account_id, basis, billing_period, anchor_local, time_zone,
                                period_ordinal, calendar_version, access_policy_version, member_allowance, price_paise, currency,
                                plan_version_id, source_reference, development_fixture, recorded_at)
                            VALUES ({term.TermId}, {f.AccountId}, 'Paid', {term.Period}, {anchor}::timestamp,
                                {BillingCalendar.Zone}, {term.Ordinal}, {BillingCalendar.Version}, {GracePolicy.Version}, {f.MemberAllowance},
                                {f.PlanSwitch?.NewPricePaise ?? f.AmountPaise}, {f.Currency}, {f.PlanVersionId}, {PaymentFulfilmentPolicy.Version},
                                {f.DevelopmentFixture}, {f.At})
                            """,
                ct);
    }

    /// <summary>Links each ordered shop under its current affiliation; false when a shop may not be covered.</summary>
    private async Task<bool> LinkShopsAsync(
        PaymentFulfilment f,
        AppliedCoverageReplacement? replacement,
        CancellationToken ct)
    {
        var candidates = await (
            from persistedRow79 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
            .AsNoTracking()
            where ((persistedRow79.AccountId != null
                && persistedRow79.AccountId == f.AccountId)
                && (persistedRow79.ShopId != null
                && (f.ShopIds).Contains((System.Guid)persistedRow79.ShopId!)))
            select new LinkCandidate((Guid)persistedRow79.ShopId!, (Guid)persistedRow79.RequestId!))
            .ToListAsync(ct);
        var scope = new PaidShopLinkScope(
                f.AccountId,
                f.OrderId,
                f.Term.TermId,
                f.Renewal?.PredecessorTermId,
                f.Fresh?.Kind == "RestoredAccess",
                replacement);
        var linked = await PaidShopLinks.LockShopsAndLinkAsync(db, scope, [..candidates
            .Select(c => (c.ShopId, c.AffiliationRequestId))], ct);
        return linked is not null;
    }

    private async Task PublishAsync(PaymentFulfilment f, CancellationToken ct)
    {
        if (f.Fresh is not null)
        {
            await RefreshRestorationHeadAsync(f, ct);
        }

        if (f.Replacement is { } change)
        {
            await publisher.PublishAsync(f.AccountId, change.OutgoingShopId, ct, evaluatedAt: f.At);
        }

        foreach (var shop in f.ShopIds.Order())
        {
            await publisher.PublishAsync(f.AccountId, shop, ct, evaluatedAt: f.At);
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.payment_fulfilment_deliveries (account_id, order_id, shop_id, shop_revision)
            SELECT account_id, {f.OrderId}, shop_id, revision FROM public.entitlement_shop_heads
            WHERE account_id = {f.AccountId} AND shop_id = ANY({f.ShopIds})
            """, ct);
    }

    private sealed record LinkCandidate(Guid ShopId, Guid AffiliationRequestId);
}
