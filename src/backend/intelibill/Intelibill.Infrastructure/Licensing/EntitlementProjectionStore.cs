using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Features.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Policies;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Licensing;

public sealed partial class EntitlementProjectionStore(
    ApplicationDbContext db,
    TimeProvider clock,
    ShopLicenceFence fence,
    [Microsoft.Extensions.DependencyInjection.FromKeyedServices(ShopTrialsV1.DeliverySection)] TimeProvider? businessClock = null,
    IOptionsMonitor<LicensingEnforcementOptions>? enforcementOptions = null,
    IAuditRecorder? auditRecorder = null,
    IAuditActorScope? auditActorScope = null)
{
    private static Error Replayed => Error.Unauthorized("Entitlement.Replayed");
    private static Error Conflict => Error.Conflict("Entitlement.EventMismatch");
    public async Task<ErrorOr<byte[]>> ApplyAsync(EntitlementSnapshotV1 snapshot, byte[] body,
        VerifiedServiceAssertion proof, CancellationToken ct)
    {
        var receipt = await ApplyWithChangeAsync(snapshot, body, proof, ct);
        return receipt.IsError ? receipt.Errors : receipt.Value.Acknowledgement;
    }

    public async Task<ErrorOr<EntitlementProjectionReceipt>> ApplyWithChangeAsync(EntitlementSnapshotV1 snapshot, byte[] body,
        VerifiedServiceAssertion proof, CancellationToken ct)
    {
        var received = EntitlementSnapshotsV1.Instant(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entered = await EnterSnapshotAsync(snapshot, ct);
        if (entered.IsError)
            return entered.Errors;
        if (!await ConsumeAsync(proof, ct))
            return Replayed;

        var result = await ApplyOnceAsync(snapshot, body, proof, received, ct);
        if (clock.GetUtcNow() >= proof.ExpiresAt)
            return Replayed;
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<ErrorOr<EntitlementProjectionReceipt>> ApplyOnceAsync(EntitlementSnapshotV1 snapshot, byte[] body,
        VerifiedServiceAssertion proof, DateTimeOffset received, CancellationToken ct)
    {
        var replay = await ReplayPriorAsync(snapshot, proof, received, ct);
        if (replay is { } replayed)
            return replayed;

        var plan = await PlanAsync(snapshot, proof, ct);
        if (await GateReplacementAsync(snapshot, plan, ct) is { } replacementError)
            return replacementError;
        if (await GateReplacementExceptionAsync(snapshot, plan, ct) is { } exceptionError)
            return exceptionError;

        var (appliedAt, enforcementActivatedAt) = ResolveApplicationInstants(plan, EntitlementSnapshotsV1.Instant(clock));
        var nextAccount = plan.Reason is null && plan.NextAccountHead;
        var nextShop = plan.Reason is null && plan.NextShopHead;
        var receipt = JsonSerializer.SerializeToUtf8Bytes(
            BuildAcknowledgement(snapshot, proof, plan, nextAccount, nextShop, appliedAt, enforcementActivatedAt),
            EntitlementSnapshotsV1.Json);
        if (!await ReserveInboxAsync(snapshot, proof.Digest, receipt, ct))
            return Conflict;

        db.Add(Evidence(snapshot, body, proof, received, appliedAt));
        if (nextAccount)
            UpdateAccount(snapshot, plan.Account);
        var activated = ApplyShopProjection(snapshot, plan, nextShop, appliedAt);
        using var auditScope = BeginLicensingAuditScope();
        StageEntitlementAuditEvents(snapshot, plan, nextAccount, nextShop, activated, appliedAt);
        await db.SaveChangesAsync(ct);
        await RecordActivationsAsync(snapshot, plan, appliedAt, ct);
        await new LeasedHttpOutbox(db).AppendAsync(snapshot.EventId, snapshot.AccountId, snapshot.ShopId,
            "Acknowledgement", receipt, SignedServiceAssertion.Digest(receipt), appliedAt, ct);
        return new EntitlementProjectionReceipt(receipt, nextAccount || nextShop || activated);
    }

    // An already-seen event id is answered from the inbox; null means this is the first delivery.
    private async Task<ErrorOr<EntitlementProjectionReceipt>?> ReplayPriorAsync(EntitlementSnapshotV1 snapshot,
        VerifiedServiceAssertion proof, DateTimeOffset received, CancellationToken ct)
    {
        var prior = await db.Database.SqlQuery<InboxRow>($"""
            SELECT digest, acknowledgement FROM public.entitlement_snapshot_inbox
            WHERE event_id = {snapshot.EventId}
            """).SingleOrDefaultAsync(ct);
        if (prior is null)
            return null;

        if (prior.Digest != proof.Digest) return Conflict;
        if (snapshot.EventId == snapshot.AffiliationRequestId)
            await db.Database.ExecuteSqlAsync($"""
                UPDATE public.entitlement_outbox SET status='Pending', attempts=0, last_failure=NULL, next_attempt_at={received}
                WHERE event_id={snapshot.EventId} AND status='DeadLetter'
                """, ct);
        return new EntitlementProjectionReceipt(prior.Acknowledgement, false);
    }

    // Reads the saved heads and decides whether and how the snapshot may advance them (review reason, candidates).
    private async Task<ApplyPlan> PlanAsync(EntitlementSnapshotV1 snapshot, VerifiedServiceAssertion proof, CancellationToken ct)
    {
        var account = await db.Set<AccountLicenseRestriction>().SingleOrDefaultAsync(row => row.AccountId == snapshot.AccountId, ct);
        var shop = await db.Set<ShopLicenseState>().SingleOrDefaultAsync(row => row.ShopId == snapshot.ShopId, ct);
        var transferring = shop is not null && shop.AccountId != snapshot.AccountId &&
            await MayActivateTransferAsync(snapshot, shop, ct);
        var bound = transferring || await HasBindingAsync(snapshot, shop, ct);
        var (reason, activatingAssignment) = await ResolveReviewReasonAsync(snapshot, proof, account, shop, bound, ct);
        var nextShopHead = reason is null && (shop is null || snapshot.Shop!.Revision > shop.Revision);
        var nextAccountHead = reason is null && (account is null || snapshot.Account!.Revision > account.Revision);
        var candShop = reason is null ? BuildCandidateShop(snapshot, shop, nextShopHead) : null;
        var candAccount = reason is null ? BuildCandidateAccount(snapshot, account, nextAccountHead) : null;
        var replacement = reason is null && nextShopHead && snapshot.Shop!.ReplacementId is { } marker
            && CanEnableTrading(candShop!, candAccount!, out _) ? marker : (Guid?)null;
        return new ApplyPlan
        {
            Account = account,
            Shop = shop,
            Transferring = transferring,
            Bound = bound,
            Reason = reason,
            ActivatingAssignment = activatingAssignment,
            NextShopHead = nextShopHead,
            NextAccountHead = nextAccountHead,
            CandShop = candShop,
            CandAccount = candAccount,
            Replacement = replacement,
        };
    }

    private async Task<(string? Reason, Guid? ActivatingAssignment)> ResolveReviewReasonAsync(EntitlementSnapshotV1 snapshot,
        VerifiedServiceAssertion proof, AccountLicenseRestriction? account, ShopLicenseState? shop, bool bound, CancellationToken ct)
    {
        // Only a backward stamp needs the preceding head's immutable signing time.
        var regresses = snapshot.Account?.UpstreamVerifiedAt < account?.UpstreamVerifiedAt ||
            snapshot.Shop?.UpstreamVerifiedAt < shop?.UpstreamVerifiedAt;
        var priorProofs = bound && regresses && await MayCorrectStampAsync(snapshot, shop, ct)
            ? await fence.ReadProofIssuanceAsync(snapshot.ShopId, ct) : null;
        var savedMarkers = bound && shop is not null && snapshot.Shop?.Revision == shop.Revision
            ? await CoverageActivationEvidence.ReadAsync(db, shop.EvidenceId, ct) : null;
        var reason = bound ? EntitlementConsumer.ReviewReason(snapshot, account, shop, priorProofs, proof.IssuedAt,
            savedMarkers?.SlotAssignment, savedMarkers?.Replacement, savedMarkers?.ReleasedReplacement,
            savedMarkers?.ReplacementException, savedMarkers?.ReplacementExceptionLeg, savedMarkers?.ReplacementExceptionGeneration)
            : "AffiliationUnresolved";
        Guid? activatingAssignment = null;
        if (reason is null)
        {
            var slotCheck = await CheckSlotActivationAsync(snapshot, account, shop, ct);
            if (slotCheck.ExceedsAllowance) reason = "ConflictingShopScope";
            else activatingAssignment = slotCheck.ActivatingAssignmentId;
        }
        return (reason, activatingAssignment);
    }

    private async Task<Error?> GateReplacementAsync(EntitlementSnapshotV1 snapshot, ApplyPlan plan, CancellationToken ct)
    {
        if (plan.Replacement is not { } id)
            return null;

        var gate = await ReplacementActivationGate.CheckAsync(db, snapshot, id, (businessClock ?? clock).GetUtcNow(), ct);
        if (gate == "Waiting") return Error.Conflict(CoverageReplacementsV1.AwaitingRelease);
        if (gate == "Invalid") plan.Reason = "ConflictingShopScope";
        else plan.ConfirmedReplacement = id;
        if (gate != "Ready") plan.Replacement = null;
        return null;
    }

    private async Task<Error?> GateReplacementExceptionAsync(EntitlementSnapshotV1 snapshot, ApplyPlan plan, CancellationToken ct)
    {
        if (plan.Reason is null && plan.NextShopHead && snapshot.Shop is
            { ReplacementExceptionId: { } exId, ReplacementExceptionLeg: { } exLeg, ReplacementExceptionGeneration: { } exGen })
        {
            var needsCheck = exLeg == CoverageReplacementExceptionsV1.OutgoingLeg
                || CanEnableTrading(plan.CandShop!, plan.CandAccount!, out _,
                    allowComplimentary: exLeg == CoverageReplacementExceptionsV1.IncomingCourtesyLeg);
            if (needsCheck)
            {
                var gate = await CoverageExceptionActivationGate.CheckAsync(db, snapshot, exId, exLeg, exGen,
                    (businessClock ?? clock).GetUtcNow(), ct);
                if (gate == "Waiting") return Error.Conflict(CoverageReplacementExceptionsV1.AwaitingRelease);
                if (gate == "Invalid") plan.Reason = "ConflictingShopScope";
                else
                {
                    plan.ConfirmedException = (exId, exLeg, exGen);
                    if (gate == "Ready") plan.ExceptionActivation = (exId, exLeg, exGen);
                }
            }
        }
        return null;
    }

    private static EntitlementAcknowledgementV1 BuildAcknowledgement(EntitlementSnapshotV1 snapshot, VerifiedServiceAssertion proof,
        ApplyPlan plan, bool nextAccount, bool nextShop, DateTimeOffset appliedAt, DateTimeOffset? enforcementActivatedAt) =>
        new(1, snapshot.EventId, proof.Digest, snapshot.AccountId, snapshot.ShopId,
            snapshot.AffiliationRequestId, snapshot.Account?.Revision, snapshot.Shop?.Revision,
            nextAccount ? snapshot.Account!.Revision : plan.Bound ? plan.Account?.Revision : null,
            nextShop ? snapshot.Shop!.Revision : plan.Bound ? plan.Shop?.Revision : null,
            plan.Reason is null ? "Applied" : "NeedsReview",
            plan.Reason ?? (nextAccount || nextShop ? "Applied" : "Superseded"),
            appliedAt, plan.ConfirmedReplacement, plan.ConfirmedException?.Id, plan.ConfirmedException?.Leg,
            plan.ConfirmedException?.Generation, enforcementActivatedAt);

    private async Task RecordActivationsAsync(EntitlementSnapshotV1 snapshot, ApplyPlan plan, DateTimeOffset appliedAt,
        CancellationToken ct)
    {
        if (plan.Replacement is { } activated)
            await ReplacementActivationGate.RecordAsync(db, snapshot, activated, appliedAt, ct);
        if (plan.ExceptionActivation is { } exActivated)
            await CoverageExceptionActivationGate.RecordAsync(db, snapshot, exActivated.Id, exActivated.Leg, exActivated.Generation, appliedAt, ct);
        if (plan.ActivatingAssignment is { } activatedId)
            await SlotActivationGate.RecordAsync(db, activatedId, snapshot.ShopId, snapshot.AccountId, snapshot.EventId, appliedAt, ct);
    }

    // The projection fence also serializes member admission. Recheck live seats whenever applying the head
    // could enable trading permission for an unactivated slot assignment (including Grace, future suspensions
    // and out-of-order early-renewal successors), while letting immediately restrictive updates through.
    // Those stay unactivated, and ShopLicenceFence keeps the shop out of trading until its own check succeeds.
    // Only a head that names an assignment reads the slot tables, so earlier signed traffic needs no new schema.
    private async Task<(bool ExceedsAllowance, Guid? ActivatingAssignmentId)> CheckSlotActivationAsync(
        EntitlementSnapshotV1 snapshot, AccountLicenseRestriction? account, ShopLicenseState? shop, CancellationToken ct)
    {
        var incomingShop = snapshot.Shop!;
        var incomingAccount = snapshot.Account!;
        var nextAccount = account is null || incomingAccount.Revision > account.Revision;
        var nextShop = shop is null || incomingShop.Revision > shop.Revision;
        if (!nextShop && !nextAccount) return (false, null);

        var candShop = BuildCandidateShop(snapshot, shop, nextShop);
        var candAccount = BuildCandidateAccount(snapshot, account, nextAccount);
        if (!CanEnableTrading(candShop, candAccount, out var allowance)) return (false, null);

        var named = nextShop ? incomingShop.SlotAssignmentId : (await CoverageActivationEvidence.ReadAsync(db, candShop.EvidenceId, ct))?.SlotAssignment;
        if (named is not { } namedId || await SlotActivationGate.FindPendingAsync(db, snapshot.ShopId, snapshot.AccountId,
                snapshot.AffiliationRequestId, namedId, ct) is not { } assignmentId)
            return (false, null);

        var activeMembers = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM public.shop_memberships
            WHERE shop_id = {snapshot.ShopId} AND status = 'Active'
            """).SingleAsync(ct);
        return activeMembers > allowance ? (true, null) : (false, assignmentId);
    }

    private static bool CanEnableTrading(ShopLicenseState shop, AccountLicenseRestriction account, out int allowance,
        bool allowComplimentary = false)
    {
        allowance = shop.MemberAllowance ?? 0;
        var validBasis = shop.Basis == "Paid" || (allowComplimentary && shop.Basis == "Complimentary");
        if (shop.State is not ("Active" or "Grace") || !validBasis || shop.TermId is null || allowance <= 0)
            return false;
        var evalAt = shop.UpstreamVerifiedAt > account.UpstreamVerifiedAt ? shop.UpstreamVerifiedAt : account.UpstreamVerifiedAt;
        if (shop.StartsAt is not { } starts || shop.AccessEndsAt is not { } ends || starts > evalAt || ends <= evalAt)
            return false;
        return LicenseProjectionPolicy.EffectiveSuspension(shop, account, evalAt) is null;
    }

    private static ShopLicenseState BuildCandidateShop(EntitlementSnapshotV1 snapshot, ShopLicenseState? saved, bool advance)
    {
        if (!advance && saved is not null) return saved;
        var s = snapshot.Shop!;
        var copy = new ShopLicenseState { ShopId = snapshot.ShopId, AccountId = snapshot.AccountId, AffiliationRequestId = snapshot.AffiliationRequestId };
        copy.Apply(s.Revision, s.UpstreamVerifiedAt, s.State, s.TermId, s.Basis, s.StartsAt, s.AccessEndsAt,
            s.NextBoundary, s.ShopCapacity, s.MemberAllowance, snapshot.EventId, s.Suspension?.Mode,
            s.Suspension?.EffectiveAt, s.Suspension?.CustomerExplanation, s.ReleasedRevision, s.ReopenedRevision, s.ClosureRevision);
        return copy;
    }

    private static AccountLicenseRestriction BuildCandidateAccount(EntitlementSnapshotV1 snapshot, AccountLicenseRestriction? saved, bool advance)
    {
        if (!advance && saved is not null) return saved;
        var a = snapshot.Account!;
        var copy = new AccountLicenseRestriction { AccountId = snapshot.AccountId };
        copy.Apply(a.Revision, a.UpstreamVerifiedAt, a.Restriction, a.ReleasedRevision, snapshot.EventId,
            a.Suspension?.EffectiveAt, a.Suspension?.CustomerExplanation, a.PreviousReleaseRevision);
        return copy;
    }

    internal async Task<ErrorOr<Success>> EnterAsync(Guid account, Guid shop, CancellationToken ct)
    {
        // These delivery transactions also bound their later inbox, evidence and outbox writes.
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        await db.Database.ExecuteSqlAsync($"""
            SELECT set_config('app.active_shop_id', {shop.ToString("D")}, true),
                set_config('app.entitlement_account_id', {account.ToString("D")}, true)
            """, ct);
        return await fence.EnterProjectionAsync(account, shop, ct);
    }

    internal async Task<bool> ConsumeAsync(VerifiedServiceAssertion proof, CancellationToken ct)
    {
        if (clock.GetUtcNow() >= proof.ExpiresAt) return false;
        await db.Database.ExecuteSqlAsync($"""
            SELECT set_config('app.entitlement_replay_id', {proof.ReplayId.ToString("D")}, true)
            """, ct);
        var count = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.entitlement_request_uses (replay_id, expires_at) VALUES ({proof.ReplayId}, {proof.ExpiresAt})
            ON CONFLICT (replay_id) DO NOTHING
            """, ct);
        return count == 1 && clock.GetUtcNow() < proof.ExpiresAt;
    }

    private async Task<bool> HasBindingAsync(EntitlementSnapshotV1 snapshot, ShopLicenseState? prior, CancellationToken ct)
    {
        if (prior is not null && (prior.AccountId != snapshot.AccountId || prior.AffiliationRequestId != snapshot.AffiliationRequestId))
            return false;
        var original = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.shop_affiliation_consent_events e
                LEFT JOIN public.shop_affiliation_delivery_receipts r ON r.event_id = e.id
                WHERE e.shop_id = {snapshot.ShopId} AND e.account_id = {snapshot.AccountId}
                    AND e.request_id = {snapshot.AffiliationRequestId} AND e.kind = 'Accepted'
                    AND r.status IS DISTINCT FROM 'NeedsReview') AS "Value"
            """).SingleAsync(ct);
        if (original || prior is null) return original;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.merchant_transfer_decisions d WHERE d.shop_id={snapshot.ShopId}
                AND d.destination_account_id={snapshot.AccountId} AND d.transfer_id={snapshot.AffiliationRequestId}
                AND d.outcome='Consumed') AS "Value"
            """).SingleAsync(ct);
    }

    private async Task<bool> ReserveInboxAsync(EntitlementSnapshotV1 snapshot, string digest, byte[] receipt, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.entitlement_snapshot_inbox (event_id, account_id, shop_id, digest, acknowledgement)
            VALUES ({snapshot.EventId}, {snapshot.AccountId}, {snapshot.ShopId}, {digest}, {receipt})
            ON CONFLICT (event_id) DO NOTHING
            """, ct) == 1;

    private void UpdateAccount(EntitlementSnapshotV1 snapshot, AccountLicenseRestriction? account)
    {
        var source = snapshot.Account!;
        if (account is null)
        {
            account = new() { AccountId = snapshot.AccountId };
            db.Add(account);
        }
        account.Apply(source.Revision, source.UpstreamVerifiedAt, source.Restriction, source.ReleasedRevision, snapshot.EventId,
            source.Suspension?.EffectiveAt, source.Suspension?.CustomerExplanation, source.PreviousReleaseRevision);
    }

    private ShopLicenseState UpdateShop(EntitlementSnapshotV1 snapshot, ShopLicenseState? shop)
    {
        var source = snapshot.Shop!;
        if (shop is null)
        {
            shop = new() { ShopId = snapshot.ShopId, AccountId = snapshot.AccountId, AffiliationRequestId = snapshot.AffiliationRequestId };
            db.Add(shop);
        }
        shop.Apply(source.Revision, source.UpstreamVerifiedAt, source.State, source.TermId, source.Basis, source.StartsAt,
            source.AccessEndsAt, source.NextBoundary, source.ShopCapacity, source.MemberAllowance, snapshot.EventId,
            source.Suspension?.Mode, source.Suspension?.EffectiveAt, source.Suspension?.CustomerExplanation,
            source.ReleasedRevision, source.ReopenedRevision, source.ClosureRevision);
        return shop;
    }

    private static LicenseGrantEvidence Evidence(EntitlementSnapshotV1 snapshot, byte[] body, VerifiedServiceAssertion proof,
        DateTimeOffset received, DateTimeOffset applied) => new()
    {
        EventId = snapshot.EventId, AccountId = snapshot.AccountId, ShopId = snapshot.ShopId,
        AffiliationRequestId = snapshot.AffiliationRequestId, AccountRevision = snapshot.Account?.Revision,
        ShopRevision = snapshot.Shop?.Revision, AccountUpstreamVerifiedAt = ValidDate(snapshot.Account?.UpstreamVerifiedAt),
        ShopUpstreamVerifiedAt = ValidDate(snapshot.Shop?.UpstreamVerifiedAt), IssuedAt = proof.IssuedAt, ReceivedAt = received,
        AppliedAt = applied, KeyId = proof.KeyId, PublicKey = proof.PublicKey, Assertion = proof.Assertion, Digest = proof.Digest,
        Payload = body,
    };

    private static DateTimeOffset? ValidDate(DateTimeOffset? value) =>
        value is { } instant && EntitlementSnapshotsV1.IsInstant(instant) ? instant : null;

    private sealed record InboxRow(string Digest, byte[] Acknowledgement);

    // Decision state shared by the planning and gating steps of one ApplyOnceAsync call.
    private sealed class ApplyPlan
    {
        public AccountLicenseRestriction? Account { get; init; }
        public ShopLicenseState? Shop { get; init; }
        public bool Transferring { get; init; }
        public bool Bound { get; init; }
        public string? Reason { get; set; }
        public Guid? ActivatingAssignment { get; init; }
        public bool NextShopHead { get; init; }
        public bool NextAccountHead { get; init; }
        public ShopLicenseState? CandShop { get; init; }
        public AccountLicenseRestriction? CandAccount { get; init; }
        public Guid? Replacement { get; set; }
        public Guid? ConfirmedReplacement { get; set; }
        public (Guid Id, string Leg, long Generation)? ExceptionActivation { get; set; }
        public (Guid Id, string Leg, long Generation)? ConfirmedException { get; set; }
    }
}

public sealed record EntitlementProjectionReceipt(byte[] Acknowledgement, bool Changed);
