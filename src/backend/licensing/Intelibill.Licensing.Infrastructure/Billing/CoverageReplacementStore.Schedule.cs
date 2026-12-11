using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageReplacementStore
{
    public async Task<ErrorOr<CoverageReplacementV1>> ScheduleAsync(Guid account, Guid term, Guid actor,
        ScheduleCoverageReplacementV1 command, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        var hash = CheckoutOrdersV1.Digest("coverage-replacement/1", term, command);
        var previous = await LookupAsync(account, actor, command.OperationKey, ct);
        if (previous is not null)
        {
            return previous.Hash == hash ? await Rows(account, now).SingleAsync(r => r.ReplacementId == previous.Id, ct)
                : Errors.Billing.OperationPayloadMismatch;
        }

        var source = await terms.SourceAsync(account, term, now, ct);
        if (source is null || ScheduledChangeValidator.ValidateSource(source, now, command.ObservedCapacity,
                command.ObservedMemberAllowance, command.ObservedEffectiveAt) is not null)
        {
            return Errors.Coverage.ReplacementChanged;
        }

        var outgoing = source.Shops.SingleOrDefault(s => s.ShopId == command.OutgoingShopId);
        if (outgoing is null)
        {
            return Errors.Coverage.ReplacementChanged;
        }

        var id = Guid.NewGuid();
        var expires = ScheduledChangeValidator.RenewalWindowEnd(source);
        await RetireObsoleteAsync(account, term, command.IncomingShopId, now, ct);
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var count = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.coverage_replacements(replacement_id,account_id,term_id,outgoing_shop_id,outgoing_shop_name,
                outgoing_affiliation_id,incoming_shop_id,incoming_shop_name,incoming_affiliation_id,capacity,member_allowance,
                effective_at,permit_deadline,created_at,expires_at,requester_id,requester_revision,operation_key,request_hash,
                source_hash,state)
            SELECT {id},{account},{term},{outgoing.ShopId},{outgoing.Name},{outgoing.RequestId},a.shop_id,a.shop_name,a.request_id,
                {source.Capacity},{command.ObservedMemberAllowance},{source.EndsAt},{command.ObservedPermitDeadline}::timestamptz,
                {now},{expires},{actor},m.revision,{command.OperationKey},{hash},{source.Hash()},'AwaitingConsent'
            FROM public.current_shop_affiliations a JOIN public.billing_account_members m USING(account_id)
            WHERE a.account_id={account} AND a.shop_id={command.IncomingShopId}
                AND m.merchant_user_id={actor} AND m.status=1 AND m.role=1
                AND public.slot_shop_eligible({account},a.shop_id,{now},'infinity')
                AND public.replacement_term_available({account},{term})
                AND public.replacement_permit_end({account},{outgoing.ShopId},{outgoing.RequestId},{now})
                    IS NOT DISTINCT FROM {command.ObservedPermitDeadline}::timestamptz
            ON CONFLICT DO NOTHING
            """, ct);
        return count == 1 ? await Rows(account, now).SingleAsync(r => r.ReplacementId == id, ct) : Errors.Coverage.ReplacementChanged;
    }

    private async Task RetireObsoleteAsync(
        Guid account,
        Guid term,
        Guid incoming,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.ReplacementEvaluatedAt, now, ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        await db.Database.ExecuteSqlAsync(
                $"""
                        UPDATE public.coverage_replacements r SET state='Blocked',reason='SourceChanged'
                        WHERE account_id={account} AND (incoming_shop_id={incoming} OR term_id={term}) AND state IN ('AwaitingConsent','Scheduled')
                            AND public.replacement_stale(r.replacement_id,{now})
                        """,
                ct);
    }

    public async Task<ErrorOr<CoverageReplacementV1>> RecoverAsync(Guid account, Guid term, Guid actor,
        Guid key, CancellationToken ct) => await LookupAsync(account, actor, key, ct) is { } prior &&
        await Rows(
            account,
            EntitlementSnapshotsV1.Instant(clock)).SingleOrDefaultAsync(
            r => r.ReplacementId == prior.Id && r.TermId == term,
            ct) is { } row
            ? row : Errors.Coverage.ReplacementNotFound;

    private Task<Operation?> LookupAsync(
        Guid account,
        Guid actor,
        Guid key,
        CancellationToken ct) =>
        db.Set<CoverageReplacementRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == account
            && persistedRow.RequesterId == actor)
            && persistedRow.OperationKey == key))
        .Select(
            persistedRow => new Operation(persistedRow.ReplacementId, persistedRow.RequestHash))
        .SingleOrDefaultAsync(ct);

    private IQueryable<CoverageReplacementV1> Rows(Guid account, DateTimeOffset now) =>
        (
        from persistedRow76 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementRecord>()
        .AsNoTracking()
        where (persistedRow76.AccountId == account)
        select new CoverageReplacementV1(
            ReplacementId: default!,
            AccountId: default!,
            TermId: default!,
            OutgoingShopId: default!,
            OutgoingShopName: default!,
            IncomingShopId: default!,
            IncomingShopName: default!,
            IncomingAffiliationId: default!,
            Capacity: default!,
            MemberAllowance: default!,
            EffectiveAt: default!,
            PermitDeadline: default!,
            CreatedAt: default!,
            ExpiresAt: default!,
            State: default!,
            Reason: default!,
            Activation: default!)
        {

            ReplacementId = persistedRow76.ReplacementId,
            AccountId = persistedRow76.AccountId,
            TermId = persistedRow76.TermId,
            OutgoingShopId = persistedRow76.OutgoingShopId,
            OutgoingShopName = persistedRow76.OutgoingShopName,
            IncomingShopId = persistedRow76.IncomingShopId,
            IncomingShopName = persistedRow76.IncomingShopName,
            IncomingAffiliationId = persistedRow76.IncomingAffiliationId,
            Capacity = (int)persistedRow76.Capacity,
            MemberAllowance = (int)persistedRow76.MemberAllowance,
            EffectiveAt = persistedRow76.EffectiveAt,
            PermitDeadline = (DateTimeOffset?)persistedRow76.PermitDeadline,
            CreatedAt = persistedRow76.CreatedAt,
            ExpiresAt = persistedRow76.ExpiresAt,
            State = ((LicensingDbContext.ReplacementStaleValue(
                persistedRow76.ReplacementId,
                now) == true) ? "Blocked" : persistedRow76.State),
            Reason = persistedRow76.Reason,
            Activation = LicensingDbContext.ReplacementActivationValue(persistedRow76.ReplacementId, now)!

        }

    );

    private sealed record Operation(Guid Id, string Hash);

    public async Task<ErrorOr<CoverageReplacementV1>> OwnerAsync(Guid account, Guid shop, Guid replacement, CancellationToken ct)
    {
        await db.SetLocalConfigsAsync(
                [
                (LicensingSessionSetting.AffiliationShopId, shop.ToString("D")),
                (LicensingSessionSetting.ReplacementId, replacement.ToString("D"))],
                ct);
        return await Rows(account, EntitlementSnapshotsV1.Instant(clock))
            .SingleOrDefaultAsync(r => r.IncomingShopId == shop
                && r.ReplacementId == replacement, ct) is { } row ? row : Errors.Coverage.ReplacementNotFound;
    }
}
