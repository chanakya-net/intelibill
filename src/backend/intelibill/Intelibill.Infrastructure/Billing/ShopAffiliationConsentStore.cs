using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class ShopAffiliationConsentStore(ApplicationDbContext db, IMembershipAuthorityRepository membership,
    IAuthSessionRepository sessions, TimeProvider clock, Licensing.ShopLicenceFence fence)
{
    internal async Task<ErrorOr<ShopAffiliationConsentV1>> RunAsync(MerchantBillingCaller caller,
        ShopAffiliationRequestV1 request, ShopAffiliationConsentAction action, Guid operation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (action != ShopAffiliationConsentAction.Read && request.Term is not null)
        {
            var entered = await fence.EnterProjectionAsync(request.AccountId, request.ShopId, ct);
            if (entered.IsError)
            {
                return entered.Errors;
            }
        }
        var owner = await LockOwnerAsync(caller, request.ShopId, ct);
        if (owner is null)
        {
            return ShopAffiliationConsentErrors.OwnerRequired;
        }

        var now = clock.GetUtcNow();
        now = new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
        if (action != ShopAffiliationConsentAction.Read)
        {
            var changed = await RecordAsync(request, owner, action, operation, now, ct);
            if (changed.IsError)
            {
                return changed.Errors;
            }
        }

        var status = await StatusAsync(request, owner, now, ct);
        await transaction.CommitAsync(ct);
        return new ShopAffiliationConsentV1(request, owner.ShopName, owner.OwnerName, status);
    }

    internal async Task<bool> IsOwnerAsync(MerchantBillingCaller caller, Guid shop, CancellationToken ct) =>
        caller.Session.ActiveShopId == shop && await db.ShopMemberships.AsNoTracking().AnyAsync(m =>
            m.ShopId == shop && m.UserId == caller.Session.UserId && m.Role == ShopRole.Owner &&
            m.Status == MembershipStatus.Active, ct);

    internal async Task<LiveOwner?> LockOwnerAsync(MerchantBillingCaller caller, Guid shop, CancellationToken ct)
    {
        var claim = caller.Session;
        if (claim.ActiveShopId != shop)
        {
            return null;
        }

        var user = await sessions.LockUserAuthorityAsync(claim.UserId, ct);
        if (user is not { IsLoginEnabled: true } || user.SecurityVersion != claim.SecurityVersion)
        {
            return null;
        }

        var session = await sessions.LockAsync(claim.UserId, claim.SessionId, ct);
        if (session is null || session.ScopeVersion != claim.ScopeVersion || session.ActiveShopId != shop ||
            session.SecurityVersion != claim.SecurityVersion || !await membership.LockShopAsync(shop, ct))
        {
            return null;
        }

        await membership.LockMembershipAsync(shop, claim.UserId, ct);
        var now = clock.GetUtcNow();
        if (!session.IsActive(now) || now.ToUnixTimeSeconds() >= caller.AccessExpiry)
        {
            return null;
        }

        return await (from m in db.ShopMemberships.AsNoTracking()
                      join s in db.Shops.AsNoTracking() on m.ShopId equals s.Id
                      join u in db.Users.AsNoTracking() on m.UserId equals u.Id
                      where m.ShopId == shop && m.UserId == claim.UserId && m.Role == ShopRole.Owner
                          && m.Status == MembershipStatus.Active
                          && ((u.Email != null && u.IsEmailVerified) || (u.PhoneNumber != null && u.IsPhoneVerified))
                      select new LiveOwner(
                          u.Id,
                          m.Id,
                          m.AuthorityVersion,
                          s.Name,
                          u.FirstName + " " + u.LastName)).SingleOrDefaultAsync(ct);
    }

    private async Task<ErrorOr<Success>> RecordAsync(
        ShopAffiliationRequestV1 request,
        LiveOwner owner,
        ShopAffiliationConsentAction action,
        Guid operation,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var kind = action switch
        {
            ShopAffiliationConsentAction.Grant => "Granted",
            ShopAffiliationConsentAction.Revoke => "Revoked",
            ShopAffiliationConsentAction.Accept => "Accepted",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        var events = await Events(request.ShopId)
            .Where(
                row => row.RequestId == request.RequestId
                || (row.ActorId == owner.ActorId
                && row.OperationKey == operation)
                || row.Kind == "Accepted")
            .ToArrayAsync(ct);
        if (events.SingleOrDefault(row => row.ActorId == owner.ActorId
                && row.OperationKey == operation) is { } replay)
        {
            return replay.RequestId == request.RequestId
                    && replay.Kind == kind
                    && replay.Matches(owner) ? Result.Success : MerchantBillingErrors.PayloadMismatch;
        }

        var prior = events
            .Where(row => row.RequestId == request.RequestId).ToArray();
        if (events.Any(row => row.Kind == "Accepted")
                || prior.Any(row => row.Kind is "Revoked"))
        {
            return ShopAffiliationConsentErrors.ConsentInvalid;
        }

        var grant = prior.SingleOrDefault(row => row.Kind == "Granted");
        if ((kind != "Revoked"
                && now >= request.ExpiresAt)
                || (kind == "Granted" ? grant is not null : grant is null
                || !grant.Matches(owner)
                || !grant.Covers(request, now)))
        {
            return ShopAffiliationConsentErrors.ConsentInvalid;
        }

        {
            var statementRow = CreateShopAffiliationConsentEventRecordForRecord(request, owner, operation, kind, now);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        return Result.Success;
    }

    private async Task<string> StatusAsync(ShopAffiliationRequestV1 request, LiveOwner owner, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await Events(request.ShopId).Where(row => row.RequestId == request.RequestId).ToArrayAsync(ct);
        if (rows.SingleOrDefault(row => row.Kind == "Accepted") is { } accepted)
        {
            return accepted.Outcome ?? "Accepted";
        }

        if (rows.Any(row => row.Kind == "Revoked"))
        {
            return "Revoked";
        }

        if (now >= request.ExpiresAt)
        {
            return "Expired";
        }

        var grant = rows.SingleOrDefault(row => row.Kind == "Granted");
        return grant is null ? "AwaitingConsent" : grant.Matches(owner) ? "Granted" : "Stale";
    }

    private IQueryable<ConsentEvent> Events(Guid shop) =>
        (
        from e in db.Set<Intelibill.Infrastructure.Data.Records.ShopAffiliationConsentEventRecord>()
        .AsNoTracking()
        from r in db.Set<Intelibill.Infrastructure.Data.Records.ShopAffiliationDeliveryReceiptRecord>()
        .AsNoTracking()
        .Where(r => (r.EventId == e.Id)).DefaultIfEmpty()
        where (e.ShopId == shop)
        select new ConsentEvent
        {

            RequestId = e.RequestId,
            ActorId = e.ActorId,
            MembershipId = e.MembershipId,
            Version = (long)e.AuthorityVersion,
            OperationKey = e.OperationKey,
            Kind = e.Kind,
            Outcome = r.Status,
            AccountId = e.AccountId,
            TermId = (Guid?)e.TermId,
            RequestExpiresAt = e.RequestExpiresAt,
            RecordedAt = e.RecordedAt

        }

    );

    private sealed record ConsentEvent
    {
        public Guid RequestId { get; init; }
        public Guid ActorId { get; init; }
        public Guid MembershipId { get; init; }
        public long Version { get; init; }
        public Guid OperationKey { get; init; }
        public string Kind { get; init; } = null!;
        public string? Outcome { get; init; }
        public Guid AccountId { get; init; }
        public Guid? TermId { get; init; }
        public DateTimeOffset RequestExpiresAt { get; init; }
        public DateTimeOffset RecordedAt { get; init; }

        internal bool Matches(
        LiveOwner owner) =>
        ActorId == owner.ActorId
                && MembershipId == owner.MembershipId
                && Version == owner.Version;
        // Acceptance and revocation answer the grant given for this exact request: same account, term and expiry.
        // PostgreSQL keeps whole microseconds, so the request's expiry is compared at that precision.
        internal bool Covers(
        ShopAffiliationRequestV1 request,
        DateTimeOffset now) =>
        AccountId == request.AccountId
                && TermId == request.Term?.TermId
                && RequestExpiresAt.UtcTicks == request.ExpiresAt.UtcTicks - request.ExpiresAt.UtcTicks % 10
                && RecordedAt <= now;
    }

    internal sealed record LiveOwner(Guid ActorId, Guid MembershipId, long Version, string ShopName, string OwnerName);
}
