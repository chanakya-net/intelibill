using System.Text.Json;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

/// <summary>Reads retained confirmation and current delivery state in one account-scoped PostgreSQL statement.</summary>
internal sealed class EntitlementSynchronizationReader(LicensingDbContext db, LicensingEntitlementTransport transport)
    : IEntitlementSynchronizationReader
{
    public async Task<IReadOnlyDictionary<Guid, EntitlementSynchronizationV1>> ReadAsync(Guid account, Guid[] shops,
        CancellationToken ct)
    {
        if (shops.Length == 0 || transport.Origin is null)
        {
            return new Dictionary<Guid, EntitlementSynchronizationV1>();
        }

        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var rows = await db.Database.SqlQuery<DeliveryRow>($"""
            SELECT a.shop_id, saved.account_revision, saved.shop_revision, m.payload AS snapshot,
                o.status, o.last_failure, ack.payload AS acknowledgement, confirmed.payload AS confirmation,
                enforced.payload AS enforcement
            FROM public.current_shop_affiliations a
            JOIN LATERAL (
                SELECT s.event_id, s.account_revision, s.shop_revision
                FROM public.entitlement_snapshots s
                WHERE s.account_id = a.account_id AND s.shop_id = a.shop_id AND s.affiliation_request_id = a.request_id
                ORDER BY s.shop_revision DESC LIMIT 1
            ) saved ON true
            JOIN public.entitlement_messages m ON m.event_id = saved.event_id
            JOIN public.entitlement_outbox o ON o.event_id = saved.event_id
            LEFT JOIN public.entitlement_merchant_inbox ack
                ON ack.event_id = saved.event_id AND ack.account_id = a.account_id AND ack.kind = 'Acknowledgement'
            LEFT JOIN LATERAL (
                SELECT i.payload FROM public.entitlement_snapshots s
                JOIN public.entitlement_outbox prior ON prior.event_id = s.event_id AND prior.status = 'Applied'
                JOIN public.entitlement_merchant_inbox i
                    ON i.event_id = s.event_id AND i.account_id = s.account_id AND i.kind = 'Acknowledgement'
                WHERE s.account_id = a.account_id AND s.shop_id = a.shop_id AND s.affiliation_request_id = a.request_id
                ORDER BY s.shop_revision DESC LIMIT 1
            ) confirmed ON true
            LEFT JOIN LATERAL (
                SELECT i.payload FROM public.entitlement_snapshots s
                JOIN public.entitlement_outbox prior ON prior.event_id = s.event_id AND prior.status = 'Applied'
                JOIN public.entitlement_merchant_inbox i
                    ON i.event_id = s.event_id AND i.account_id = s.account_id AND i.kind = 'Acknowledgement'
                WHERE s.account_id = a.account_id AND s.shop_id = a.shop_id AND s.affiliation_request_id = a.request_id
                    AND CASE
                        WHEN position('"enforcementActivatedAt"'::bytea in i.payload) > 0
                            AND pg_input_is_valid(convert_from(i.payload, 'UTF8'), 'jsonb')
                        THEN convert_from(i.payload, 'UTF8')::jsonb->>'enforcementActivatedAt' IS NOT NULL
                        ELSE false
                    END
                ORDER BY s.shop_revision DESC LIMIT 1
            ) enforced ON true
            WHERE a.account_id = {account} AND a.shop_id = ANY({shops})
            """).ToListAsync(ct);
        return rows.ToDictionary(row => row.ShopId, Project);
    }

    public async Task<bool> HasEnforcedShopAsync(Guid account, CancellationToken ct)
    {
        if (transport.Origin is null)
        {
            return false;
        }

        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var payloads = await db.Database.SqlQuery<byte[]>($"""
            SELECT i.payload AS "Value"
            FROM public.current_shop_affiliations a
            JOIN public.entitlement_snapshots s
                ON s.account_id = a.account_id AND s.shop_id = a.shop_id AND s.affiliation_request_id = a.request_id
            JOIN public.entitlement_outbox o
                ON o.event_id = s.event_id AND o.status = 'Applied'
            JOIN public.entitlement_merchant_inbox i
                ON i.event_id = s.event_id AND i.account_id = s.account_id AND i.kind = 'Acknowledgement'
            WHERE a.account_id = {account}
                AND CASE
                    WHEN position('"enforcementActivatedAt"'::bytea in i.payload) > 0
                        AND pg_input_is_valid(convert_from(i.payload, 'UTF8'), 'jsonb')
                    THEN convert_from(i.payload, 'UTF8')::jsonb->>'enforcementActivatedAt' IS NOT NULL
                    ELSE false
                END
            ORDER BY s.shop_revision DESC
            """).ToListAsync(ct);

        return payloads.Any(payload => ValidConfirmed(ReadReceipt(payload))?.EnforcementActivatedAt is not null);
    }

    private static EntitlementSynchronizationV1 Project(DeliveryRow row)
    {
        var snapshot = JsonSerializer.Deserialize<EntitlementSnapshotV1>(row.Snapshot, EntitlementSnapshotsV1.Json)!;
        var current = ReadReceipt(row.Acknowledgement);
        var confirmed = ValidConfirmed(row.Status == "Applied" ? current : ReadReceipt(row.Confirmation));
        var enforced = ValidConfirmed(ReadReceipt(row.Enforcement));
        // Never regress enforcement activation from non-null to null across confirmed acknowledgements.
        DateTimeOffset? enforcementActivatedAt = confirmed is null
            ? null
            : confirmed.EnforcementActivatedAt
                ?? (enforced?.EnforcementActivatedAt is { } prior && prior <= confirmed.AppliedAt ? prior : null);

        var (state, delivery, attention) = row.Status switch
        {
            "Applied" when confirmed?.AppliedAccountRevision >= row.AccountRevision &&
                confirmed.AppliedShopRevision >= row.ShopRevision => ("Applied", "Acknowledged", null),
            "NeedsReview" when current is { Outcome: "NeedsReview" } &&
                SubscriptionStatusV1.ReviewDispositions.Contains(current.Disposition) =>
                ("NeedsReview", "Acknowledged", current.Disposition),
            "Applied" or "NeedsReview" => ("NeedsReview", "Acknowledged", "InvalidAcknowledgement"),
            "DeadLetter" => ("NeedsReview", "DeadLetter", row.LastFailure ?? "DeliveryUnconfirmed"),
            "AwaitingAcknowledgement" => ("Pending", "AwaitingAcknowledgement", null),
            "Leased" when row.LastFailure == "AcknowledgementMissing" => ("Pending", "AwaitingAcknowledgement", null),
            "Pending" or "Leased" when row.LastFailure is null => ("Pending", "Queued", null),
            _ => ("Pending", "Retrying", (string?)null),
        };
        return new(state, delivery, row.AccountRevision, row.ShopRevision, snapshot.Shop!.UpstreamVerifiedAt,
            confirmed?.AppliedAccountRevision, confirmed?.AppliedShopRevision, confirmed?.AppliedAt, attention,
            enforcementActivatedAt);
    }

    private static EntitlementAcknowledgementV1? ValidConfirmed(EntitlementAcknowledgementV1? ack) =>
        ack is
        {
            Outcome: "Applied", Disposition: "Applied" or "Superseded",
            AccountRevision: > 0, ShopRevision: > 0, AppliedAccountRevision: > 0, AppliedShopRevision: > 0
        } &&
        EntitlementSnapshotsV1.IsInstant(ack.AppliedAt) &&
        ack.AppliedAccountRevision >= ack.AccountRevision &&
        ack.AppliedShopRevision >= ack.ShopRevision &&
        (ack.EnforcementActivatedAt is not { } activated ||
            (EntitlementSnapshotsV1.IsInstant(activated) && activated <= ack.AppliedAt))
            ? ack
            : null;

    private static EntitlementAcknowledgementV1? ReadReceipt(byte[]? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        { return JsonSerializer.Deserialize<EntitlementAcknowledgementV1>(payload, EntitlementSnapshotsV1.Json); }
        catch (JsonException) { return null; }
    }

    private sealed record DeliveryRow(Guid ShopId, long AccountRevision, long ShopRevision, byte[] Snapshot,
        string Status, string? LastFailure, byte[]? Acknowledgement, byte[]? Confirmation, byte[]? Enforcement);
}
