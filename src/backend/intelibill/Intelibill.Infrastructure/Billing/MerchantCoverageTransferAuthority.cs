using Intelibill.Shared.Web.Persistence;
using System.Data;
using ErrorOr;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Infrastructure.Billing;

public interface ICoverageTransferAuthorityReceiver
{
    Task<ErrorOr<CoverageTransferShopAuthorityV1>> CheckAsync(CoverageTransferShopAuthorityCheckV1 check,
        VerifiedServiceAssertion proof, CancellationToken ct);
}

/// <summary>
/// Answers licensing's signed review-time question about the named shop. Under the shop projection fence it locks
/// user → shop → membership and reads the live verified owner, the exact accepted consent, any later revocation,
/// the shop's actual affiliation and its actual unexpired permits. The answer proves one instant only.
/// </summary>
internal sealed class MerchantCoverageTransferAuthority(
    ApplicationDbContext db, ShopLicenceFence fence, EntitlementProjectionStore projection,
    IMembershipAuthorityRepository memberships, IAuthSessionRepository sessions, TimeProvider transportClock,
    [FromKeyedServices(ShopTrialsV1.DeliverySection)] TimeProvider businessClock) : ICoverageTransferAuthorityReceiver
{
    private static Error Unavailable => Error.Failure("Coverage.TransferAuthorityUnavailable");

    public async Task<ErrorOr<CoverageTransferShopAuthorityV1>> CheckAsync(CoverageTransferShopAuthorityCheckV1 c,
        VerifiedServiceAssertion proof, CancellationToken ct)
    {
        if (!c.IsValid())
        {
            return Error.Validation("Coverage.TransferInvalid");
        }

        if (c.Deadline <= transportClock.GetUtcNow() || c.Deadline > proof.ExpiresAt)
        {
            return Error.Unauthorized();
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            await db.SetLocalConfigsAsync(
            [("app.active_shop_id", c.ShopId.ToString("D")),
                ("app.entitlement_account_id", c.AccountId.ToString("D"))],
            ct);
            if ((await fence.EnterProjectionAsync(c.AccountId, c.ShopId, ct)).IsError)
            {
                return Unavailable;
            }

            if (!await projection.ConsumeAsync(proof, ct))
            {
                return Error.Unauthorized();
            }

            await sessions.LockUserAuthorityAsync(c.ExpectedActorId, ct);
            await memberships.LockShopAsync(c.ShopId, ct);
            await memberships.LockMembershipAsync(c.ShopId, c.ExpectedActorId, ct);
            var now = EntitlementSnapshotsV1.Instant(businessClock);
            var seen = await InspectAsync(c, now, ct);
            if (seen is null)
            {
                return Unavailable;
            }

            if (transportClock.GetUtcNow() >= c.Deadline)
            {
                return Error.Unauthorized();
            }

            await tx.CommitAsync(ct);
            return new CoverageTransferShopAuthorityV1(CoverageTransfersV1.SchemaVersion, c.Challenge, c.TransferId, c.ShopId,
                c.ExpectedConsentEventId,
                seen.Reason is null,
                seen.Reason,
                seen.PermitCount,
                seen.MaxPermitValidUntil,
                now,
                seen.PermitDigest);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return Unavailable;
        }
    }

    private Task<Inspection?> InspectAsync(
        CoverageTransferShopAuthorityCheckV1 c,
        DateTimeOffset now,
        CancellationToken ct) =>
        db.CoverageTransferShopInspect(
            c.AccountId,
            c.ShopId,
            c.AffiliationRequestId,
            c.TransferId,
            c.ExpectedConsentEventId,
            c.ExpectedActorId,
            c.ExpectedMembershipId,
            c.ExpectedAuthorityVersion,
            c.ProposalRevision,
            c.TermsDigest,
            now)
        .AsNoTracking()
        .Select(
            persistedRow => new Inspection(
            persistedRow.Reason,
            (int)persistedRow.PermitCount!,
            (DateTimeOffset?)persistedRow.MaxPermitValidUntil,
            persistedRow.PermitDigest!))
        .SingleOrDefaultAsync(ct);

    private sealed record Inspection(string? Reason, int PermitCount, DateTimeOffset? MaxPermitValidUntil, string PermitDigest);
}
