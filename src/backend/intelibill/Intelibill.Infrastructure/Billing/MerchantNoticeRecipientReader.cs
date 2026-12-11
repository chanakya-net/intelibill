using Intelibill.Infrastructure.Data.Records;
using System.Data;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Infrastructure.Billing;

public interface INoticeRecipientAuthorityReceiver
{
    Task<ErrorOr<NoticeRecipientAuthorityResponseV1>> InspectAsync(
        NoticeRecipientAuthorityRequestV1 request,
        VerifiedServiceAssertion proof,
        CancellationToken ct);
}

/// <summary>
/// Answers licensing's signed notice-recipient query with live verified merchant identities,
/// preferred languages, and paged active shop memberships. Validates the exact
/// <c>(shop, account, affiliation)</c> binding before returning any shop roster and minimizes
/// personal data on the wire (never exporting raw phone numbers or staff email addresses).
/// </summary>
internal sealed class MerchantNoticeRecipientReader(
    ApplicationDbContext db,
    EntitlementProjectionStore projection,
    TimeProvider transportClock,
    [FromKeyedServices(ShopTrialsV1.DeliverySection)] TimeProvider businessClock)
    : INoticeRecipientAuthorityReceiver
{
    public async Task<ErrorOr<NoticeRecipientAuthorityResponseV1>> InspectAsync(
        NoticeRecipientAuthorityRequestV1 request,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        if (!request.IsValid())
        {
            return Errors.Notifications.RecipientAuthorityInvalid;
        }

        if (request.Deadline <= transportClock.GetUtcNow() || request.Deadline > proof.ExpiresAt)
        {
            return Errors.Notifications.RecipientAuthorityUnauthorized;
        }

        try
        {
            return await ExecuteInspectionTransactionAsync(request, proof, ct);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return Errors.Notifications.RecipientAuthorityUnavailable;
        }
    }

    private async Task<ErrorOr<NoticeRecipientAuthorityResponseV1>> ExecuteInspectionTransactionAsync(
        NoticeRecipientAuthorityRequestV1 request,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        if (request.ShopId is { } shopId)
        {
            await db.SetLocalConfigsAsync(
            [("app.active_shop_id", shopId.ToString("D")),
                ("app.entitlement_account_id", request.AccountId.ToString("D"))],
            ct);
        }

        if (!await projection.ConsumeAsync(proof, ct))
        {
            return Errors.Notifications.RecipientAuthorityUnauthorized;
        }

        var observedAt = EntitlementSnapshotsV1.Instant(businessClock);
        var (affiliationMatches, shopMembers, nextCursor) = await ReadShopRosterIfBoundAsync(request, ct);
        var actors = request.ShopId is null
            ? await ReadRequestedActorsAsync(request.ActorIds, ct)
            : [];

        if (transportClock.GetUtcNow() >= request.Deadline)
        {
            return Errors.Notifications.RecipientAuthorityUnauthorized;
        }

        await tx.CommitAsync(ct);
        return new NoticeRecipientAuthorityResponseV1(
            LicenseNoticesV1.SchemaVersion,
            request.Challenge,
            request.AccountId,
            request.ShopId,
            request.AffiliationRequestId,
            affiliationMatches,
            observedAt,
            actors,
            shopMembers,
            nextCursor);
    }

    private async Task<(bool Matches, NoticeRecipientActorV1[] Members, Guid? NextCursor)> ReadShopRosterIfBoundAsync(
        NoticeRecipientAuthorityRequestV1 request,
        CancellationToken ct)
    {
        if (request.ShopId is not { } targetShop || request.AffiliationRequestId is not { } affiliationId)
        {
            return (true, [], null);
        }

        var matches = await MatchesKnownAffiliationAsync(targetShop, request.AccountId, affiliationId, ct);
        if (!matches)
        {
            return (false, [], null);
        }

        var (members, nextCursor) = await ReadShopMemberPageAsync(targetShop, request.AfterUserId, request.PageSize, ct);
        return (true, members, nextCursor);
    }

    private async Task<bool> MatchesKnownAffiliationAsync(
        Guid shopId,
        Guid expectedAccountId,
        Guid expectedAffiliationRequestId,
        CancellationToken ct)
    {
        var projected = await db.Set<Intelibill.Domain.Entities.ShopLicenseState>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.ShopId == shopId)
            .Select(
                persistedRow => new ProjectedBindingRow(persistedRow.AccountId, persistedRow.AffiliationRequestId))
            .ToListAsync(ct);
        if (projected is [var current])
        {
            return current.AccountId == expectedAccountId
                    && current.AffiliationRequestId == expectedAffiliationRequestId;
        }

        // Before the first entitlement projection arrives, require independently confirmed merchant
        // affiliation consent for the exact (shop, account, request_id) binding.
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        return await db.Database.SqlQuery<bool>(
                $"""
                                    SELECT EXISTS (
                                        SELECT FROM public.shop_affiliation_consent_events e
                                        LEFT JOIN public.shop_affiliation_delivery_receipts r ON r.event_id = e.id
                                        WHERE e.shop_id = {shopId}
                                          AND e.account_id = {expectedAccountId}
                                          AND e.request_id = {expectedAffiliationRequestId}
                                          AND e.kind = 'Accepted'
                                          AND r.status IS DISTINCT FROM 'NeedsReview'
                                          AND NOT EXISTS (
                                              SELECT FROM public.shop_affiliation_consent_events rev
                                              WHERE rev.shop_id = e.shop_id
                                                AND rev.request_id = e.request_id
                                                AND rev.kind = 'Revoked'
                                          )
                                    ) AS "Value"
                                    """)
            .SingleAsync(ct);
    }

    private async Task<(NoticeRecipientActorV1[] Members, Guid? NextCursor)> ReadShopMemberPageAsync(
        Guid shopId,
        Guid? afterUserId,
        int pageSize,
        CancellationToken ct)
    {
        var query = from membership in db.ShopMemberships.AsNoTracking()
                    join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
                    where membership.ShopId == shopId
                        && membership.Status == MembershipStatus.Active
                    select new
                    {
                        user.Id,
                        user.IsLoginEnabled,
                        user.IsEmailVerified,
                        user.Email,
                        user.IsPhoneVerified,
                        user.PhoneNumber,
                        user.Language,
                        membership.Role,
                        membership.AuthorityVersion,
                    };

        if (afterUserId is { } cursor)
        {
            query = query.Where(row => row.Id.CompareTo(cursor) > 0);
        }

        var rows = await query
            .OrderBy(row => row.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > pageSize;
        var page = rows.Take(pageSize)
            .Select(row => ToActor(
                (row.Id, row.IsLoginEnabled),
                (row.IsEmailVerified, row.Email),
                (row.IsPhoneVerified, row.PhoneNumber),
                row.Language,
                (row.Role.ToString(), row.AuthorityVersion),
                includeEmail: row.Role == ShopRole.Owner))
            .ToArray();
        var nextCursor = hasMore && page.Length > 0 ? page[^1].UserId : (Guid?)null;
        return (page, nextCursor);
    }

    private async Task<NoticeRecipientActorV1[]> ReadRequestedActorsAsync(
        Guid[] actorIds,
        CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .Where(user => actorIds.Contains(user.Id))
            .OrderBy(user => user.Id)
            .Select(user => new
            {
                user.Id,
                user.IsLoginEnabled,
                user.IsEmailVerified,
                user.Email,
                user.IsPhoneVerified,
                user.PhoneNumber,
                user.Language,
            })
            .ToListAsync(ct);

        return users.Select(user => ToActor(
            (user.Id, user.IsLoginEnabled),
            (user.IsEmailVerified, user.Email),
            (user.IsPhoneVerified, user.PhoneNumber),
            user.Language,
            (null, null),
            includeEmail: true)).ToArray();
    }

    private static NoticeRecipientActorV1 ToActor(
        (Guid UserId, bool IsLoginEnabled) actor,
        (bool Verified, string? Address) mailbox,
        (bool Verified, string? Number) mobile,
        string? language,
        (string? Role, long? AuthorityVersion) membership,
        bool includeEmail)
    {
        var (userId, isLoginEnabled) = actor;
        var (isEmailVerified, email) = mailbox;
        var (isPhoneVerified, phone) = mobile;
        var (shopRole, authorityVersion) = membership;
        var hasVerifiedEmail = isLoginEnabled && isEmailVerified && !string.IsNullOrWhiteSpace(email);
        var hasVerifiedPhone = isLoginEnabled && isPhoneVerified && !string.IsNullOrWhiteSpace(phone);
        var verifiedEmail = includeEmail && hasVerifiedEmail ? email!.Trim().ToLowerInvariant() : null;
        return new NoticeRecipientActorV1(
            userId,
            isLoginEnabled,
            hasVerifiedEmail,
            verifiedEmail,
            hasVerifiedPhone,
            LicenseNoticesV1.NormalizeLocale(language),
            shopRole,
            authorityVersion);
    }

    private sealed record ProjectedBindingRow(Guid AccountId, Guid AffiliationRequestId);
}
