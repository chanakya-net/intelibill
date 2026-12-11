using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Infrastructure.Licensing;

internal sealed partial class MerchantReductionReservationStore
{

    private IQueryable<ManifestShopRow> ManifestRows(
        ReductionReservationV1 c) =>
        db.Set<ReductionManifestShopRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == c.AccountId
            && persistedRow.ScheduleId == c.ScheduleId)
            && persistedRow.Generation == c.Generation))
        .OrderBy(persistedRow => persistedRow.ShopId)
        .Select(
            persistedRow => new ManifestShopRow(
            persistedRow.ShopId,
            persistedRow.AffiliationRequestId,
            persistedRow.Retained,
            (int)persistedRow.ExpectedActiveMembers,
            persistedRow.ExpectedSeatHash));

    private IQueryable<FenceShopRow> LiveFenceRows(
        ReductionReservationV1 c) =>
        db.ReductionFenceShops(c.AccountId, c.TermId)
        .AsNoTracking()
        .Select(
            persistedRow => new FenceShopRow(
            (Guid)persistedRow.ShopId!,
            (Guid)persistedRow.AffiliationId!,
            persistedRow.State!,
            (DateTimeOffset)persistedRow.StartsAt!,
            (DateTimeOffset)persistedRow.AccessEndsAt!,
            (int)persistedRow.Capacity!,
            (int)persistedRow.Members!,
            (int)persistedRow.ActiveMembers!,
            persistedRow.SeatHash!,
            persistedRow.SuspensionMode,
            (bool)persistedRow.Closed!,
            persistedRow.AccountRestriction!));

    private IQueryable<long> SourceRevisionRows(ReductionReservationV1 c) =>
        db.SelectScalar(
            () => ((
        from persistedRow10 in db.Set<Intelibill.Infrastructure.Data.Records.CapacityReservationReceiptRecord>()
        .AsNoTracking()
        where (((persistedRow10.AccountId == c.AccountId)
            && (persistedRow10.TermId == c.TermId))
            && (persistedRow10.Outcome == "Applied"))
        select (long?)persistedRow10.Revision).Max() ?? 0));

    private static ReductionReceiptV1 CreateReceipt(
        ReductionReservationV1 c,
        VerifiedServiceAssertion proof,
        string outcome,
        string? reason,
        ReductionReceiptConflictV1[]? conflicts) =>
        new ReductionReceiptV1(
            1,
            c.EventId,
            c.ScheduleId,
            c.OrderId,
            c.AccountId,
            c.TermId,
            c.RoutingShopId,
            c.Phase,
            c.Generation,
            proof.Digest,
            outcome,
            reason,
            conflicts);

    private static StagedAuditEvent CreateReservationAudit(
        ReductionReservationV1 c,
        string outcome,
        string? reason) =>
        new StagedAuditEvent(
            c.RoutingShopId,
            AuditActions.LicenceReductionReservationDecided,
            AuditCategory.Fact,
            new AuditEntityRef("ReductionReservation", c.ScheduleId.ToString("D")),
            Summary: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventId"] = c.EventId.ToString("D"),
                ["accountId"] = c.AccountId.ToString("D"),
                ["termId"] = c.TermId.ToString("D"),
                ["generation"] = c.Generation.ToString(CultureInfo.InvariantCulture),
                ["phase"] = c.Phase,
                ["outcome"] = outcome,
                ["reason"] = reason,
            });

    private static bool SourceMatches(
        ReductionReservationV1 c,
        ManifestShopRow[] manifest,
        FenceShopRow[] live,
        long sourceRevision)
    {
        var retained = manifest
            .Where(m => m.Retained).ToArray();
        if (manifest.Length != c.TotalSourceShops
                || retained.Length != c.RetainedShopCount
                || live.Length != c.TotalSourceShops
                || sourceRevision != c.SourceRevision)
        {
            return false;
        }

        if (ReductionTransportV1.BindingDigest(manifest
            .Select(m => (m.ShopId, m.AffiliationRequestId))) != c.SourceBindingDigest
                || ReductionTransportV1.BindingDigest(retained
            .Select(m => (m.ShopId, m.AffiliationRequestId))) != c.RetainedBindingDigest
                || ReductionTransportV1.BindingDigest(live
            .Select(l => (l.ShopId, l.AffiliationId))) != c.SourceBindingDigest)
        {
            return false;
        }

        var liveSuspended = live.Any(r => r.State == "Suspended")
                || live[0].AccountRestriction != "Unrestricted";
        if (liveSuspended != c.SuspensionDisclosed)
        {
            return false;
        }

        foreach (var row in live)
        {
            var validState = row.State is "Active" or "Grace" or "Expired"
                    || (c.SuspensionDisclosed
                    && row.State == "Suspended");
            if (!validState
                    || row.Closed
                    || row.StartsAt != c.PriorStartsAt
                    || row.AccessEndsAt < c.PriorPaidThrough
                    || row.Capacity != c.PriorCapacity
                    || row.Members != c.PriorMembers)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Semantic fence hash covering coverage bindings, effective allowances, restrictions and seat versions.
    /// Intentionally excludes raw projection revisions and state ticks so heartbeats or Active->Grace never drift.
    /// </summary>
    private static string? ComputeSemanticFenceHash(FenceShopRow[] live)
    {
        if (live.Length == 0)
        {
            return null;
        }

        var canonical = string.Join(
                ',',
                live
            .OrderBy(r => r.ShopId)
            .Select(
                r =>
                    $"{r.ShopId:D}/{r.AffiliationId:D}/{CheckoutOrdersV1.Instant(r.StartsAt)}/{r.Capacity}/{r.Members}/{r.SuspensionMode ?? "-"}/{(r.Closed ? 1 : 0)}/{r.ActiveMembers}/{r.SeatHash}")) + "/" + live[
                    0].AccountRestriction;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

}
