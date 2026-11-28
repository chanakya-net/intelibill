using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

public partial class AccessAttention
{
    private static void AddFactRows(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($"""
            CREATE FUNCTION public.access_attention_fact_rows(
                p_caps integer,
                p_account uuid,
                p_kind text,
                p_item_id uuid,
                p_evaluated_at timestamp with time zone,
                p_credential_now timestamp with time zone,
                p_ending_within_minutes integer,
                p_ack_age_minutes integer)
                RETURNS TABLE(
                    item_kind text,
                    sub_kind text,
                    item_id uuid,
                    account_id uuid,
                    shop_id uuid,
                    affiliation_id uuid,
                    term_id uuid,
                    exception_id uuid,
                    transfer_id uuid,
                    case_id uuid,
                    recovery_id uuid,
                    affected_shop_count integer,
                    source_at timestamp with time zone,
                    expires_at timestamp with time zone,
                    status text,
                    detail text,
                    actor_guidance text,
                    saved_state text,
                    saved_account_revision bigint,
                    saved_shop_revision bigint,
                    saved_at timestamp with time zone,
                    applied_account_revision bigint,
                    applied_shop_revision bigint,
                    merchant_applied_at timestamp with time zone,
                    event_id uuid,
                    message_kind text,
                    outbox_status text,
                    failure_code text,
                    attempts integer,
                    generation bigint,
                    device_observation_state text,
                    observed_devices integer,
                    outstanding_permits integer,
                    known_permit_end timestamp with time zone,
                    last_contact_at timestamp with time zone,
                    last_synchronized_at timestamp with time zone,
                    last_permit_issued_at timestamp with time zone,
                    authority_verified_at timestamp with time zone,
                    permit_account_revision bigint,
                    permit_shop_revision bigint,
                    disconnected_queues text,
                    recovery_reason text,
                    recovery_verification text,
                    action_kind text,
                    action_shop_id uuid,
                    action_focus text)
                LANGUAGE sql STABLE SET search_path TO pg_catalog
            AS $$
                WITH
                {ShopBaselineCtes},
                {StaleAcknowledgementCtes},
                {EndingExceptionCtes},
                {PendingCapacityCtes},
                {DeliveryDeadLetterCtes},
                {ReviewedRecoveryCte},
                all_rows AS (
                    SELECT * FROM stale_acknowledgement_rows
                    UNION ALL
                    SELECT * FROM ending_exception_rows
                    UNION ALL
                    SELECT * FROM pending_capacity_rows
                    UNION ALL
                    SELECT * FROM delivery_dead_letter_rows
                    UNION ALL
                    SELECT * FROM reviewed_recovery_rows
                )
                SELECT *
                FROM all_rows r
                WHERE (p_kind IS NULL OR r.item_kind = p_kind)
                  AND (p_item_id IS NULL OR r.item_id = p_item_id)
            $$;
            REVOKE ALL ON FUNCTION public.access_attention_fact_rows(
                integer,
                uuid,
                text,
                uuid,
                timestamp with time zone,
                timestamp with time zone,
                integer,
                integer) FROM PUBLIC;
            """);

    private const string ShopBaselineCtes = """
        shop_confirmed AS (
            SELECT
                a.account_id,
                a.shop_id,
                a.request_id AS affiliation_id,
                conf.applied_account_revision,
                conf.applied_shop_revision,
                conf.merchant_applied_at
            FROM public.current_shop_affiliations a
            LEFT JOIN LATERAL (
                SELECT
                    (ack.body->>'appliedAccountRevision')::bigint AS applied_account_revision,
                    (ack.body->>'appliedShopRevision')::bigint AS applied_shop_revision,
                    (ack.body->>'appliedAt')::timestamptz AS merchant_applied_at
                FROM public.entitlement_snapshots s
                JOIN public.entitlement_outbox o
                    ON o.event_id = s.event_id AND o.status = 'Applied'
                JOIN public.entitlement_merchant_inbox i
                    ON i.event_id = s.event_id
                   AND i.account_id = s.account_id
                   AND i.kind = 'Acknowledgement'
                CROSS JOIN LATERAL (SELECT convert_from(i.payload, 'UTF8')::jsonb AS body) ack
                WHERE s.account_id = a.account_id
                  AND s.shop_id = a.shop_id
                  AND s.affiliation_request_id = a.request_id
                  AND ack.body->>'outcome' = 'Applied'
                  AND ack.body->>'disposition' IN ('Applied', 'Superseded')
                  AND (ack.body->>'accountRevision')::bigint > 0
                  AND (ack.body->>'shopRevision')::bigint > 0
                  AND (ack.body->>'appliedAccountRevision')::bigint >= (ack.body->>'accountRevision')::bigint
                  AND (ack.body->>'appliedShopRevision')::bigint >= (ack.body->>'shopRevision')::bigint
                  AND (ack.body->>'appliedAt') IS NOT NULL
                ORDER BY s.shop_revision DESC
                LIMIT 1
            ) conf ON true
            WHERE (p_caps & 15) <> 0
              AND (p_kind IS NULL OR p_kind IN ('StaleAcknowledgement', 'DeliveryDeadLetter'))
              AND (p_account IS NULL OR a.account_id = p_account)
        ),
        shop_latest AS (
            SELECT
                a.account_id,
                a.shop_id,
                a.request_id AS affiliation_id,
                latest.event_id,
                latest.account_revision,
                latest.shop_revision,
                latest.upstream_verified_at,
                o.status AS outbox_status,
                o.last_failure,
                o.attempts
            FROM public.current_shop_affiliations a
            JOIN LATERAL (
                SELECT
                    s.event_id,
                    s.account_revision,
                    s.shop_revision,
                    (convert_from(m.payload, 'UTF8')::jsonb->'shop'->>'upstreamVerifiedAt')::timestamptz AS upstream_verified_at
                FROM public.entitlement_snapshots s
                JOIN public.entitlement_messages m ON m.event_id = s.event_id
                WHERE s.account_id = a.account_id
                  AND s.shop_id = a.shop_id
                  AND s.affiliation_request_id = a.request_id
                ORDER BY s.shop_revision DESC
                LIMIT 1
            ) latest ON true
            JOIN public.entitlement_outbox o ON o.event_id = latest.event_id
            WHERE (p_caps & 15) <> 0
              AND (p_kind IS NULL OR p_kind IN ('StaleAcknowledgement', 'DeliveryDeadLetter'))
              AND (p_account IS NULL OR a.account_id = p_account)
        ),
        shop_devices AS (
            SELECT
                s.account_id,
                s.shop_id,
                s.affiliation_id,
                s.devices,
                s.outstanding_permits,
                s.known_permit_end,
                s.last_contact_at,
                s.last_synchronized_at,
                s.last_permit_issued_at,
                deciding.authority_verified_at,
                deciding.account_revision,
                deciding.shop_revision
            FROM (
                SELECT
                    o.account_id,
                    o.shop_id,
                    o.affiliation_request_id AS affiliation_id,
                    count(DISTINCT o.device_ref)::int AS devices,
                    (count(*) FILTER (WHERE o.valid_until > p_evaluated_at))::int AS outstanding_permits,
                    max(o.valid_until) AS known_permit_end,
                    max(o.observed_at) AS last_contact_at,
                    max(o.observed_at) FILTER (WHERE o.observation = 'OfflineSync') AS last_synchronized_at,
                    max(o.observed_at) FILTER (WHERE o.observation = 'PermitIssued') AS last_permit_issued_at
                FROM public.offline_device_observations o
                JOIN public.current_shop_affiliations a
                    ON a.account_id = o.account_id
                   AND a.shop_id = o.shop_id
                   AND a.request_id = o.affiliation_request_id
                WHERE (p_caps & 13) <> 0
                  AND (p_kind IS NULL OR p_kind IN ('StaleAcknowledgement', 'DeliveryDeadLetter'))
                  AND (p_account IS NULL OR o.account_id = p_account)
                GROUP BY o.account_id, o.shop_id, o.affiliation_request_id
            ) s
            LEFT JOIN LATERAL (
                SELECT b.authority_verified_at, b.account_revision, b.shop_revision
                FROM public.offline_device_observations b
                WHERE b.account_id = s.account_id
                  AND b.shop_id = s.shop_id
                  AND b.affiliation_request_id = s.affiliation_id
                  AND b.valid_until = s.known_permit_end
                ORDER BY b.observed_at DESC, b.event_id
                LIMIT 1
            ) deciding ON true
        ),
        open_unmatched_cases AS (
            SELECT
                c.account_id,
                c.order_id,
                c.attempt_id,
                c.manual_receipt_id,
                c.case_id,
                c.classification,
                c.observed_at,
                coalesce(d.disposition, '') AS disposition
            FROM public.unmatched_payments c
            LEFT JOIN public.payment_review_decisions d
                ON d.account_id = c.account_id AND d.case_id = c.case_id
            WHERE (p_caps & 6) <> 0
              AND (p_kind IS NULL OR p_kind IN ('PendingCapacity', 'DeliveryDeadLetter'))
              AND (p_account IS NULL OR c.account_id = p_account)
              AND coalesce(d.disposition, '') NOT IN ('NoAccessDecisionRecorded', 'AcceptedTermsRecovered')
              AND NOT (
                  d.case_id IS NULL
                  AND (
                      (
                          c.attempt_id IS NOT NULL
                          AND EXISTS (
                              SELECT FROM public.verified_payments v
                              WHERE v.account_id = c.account_id
                                AND v.order_id = c.order_id
                                AND v.attempt_id = c.attempt_id
                                AND v.provider_id = c.provider_id
                                AND v.provider_account_id = c.receiving_account_id
                                AND v.environment = c.environment
                                AND v.provider_payment_reference = c.provider_payment_reference
                          )
                          AND (
                              EXISTS (
                                  SELECT FROM public.payment_fulfilments pf
                                  WHERE pf.account_id = c.account_id
                                    AND pf.order_id = c.order_id
                                    AND pf.attempt_id = c.attempt_id
                              )
                              OR EXISTS (
                                  SELECT FROM public.capacity_increases ci
                                  WHERE ci.account_id = c.account_id
                                    AND ci.order_id = c.order_id
                                    AND ci.attempt_id = c.attempt_id
                                    AND ci.state = 'Applied'
                              )
                              OR EXISTS (
                                  SELECT FROM public.scheduled_capacity_reductions sr
                                  WHERE sr.account_id = c.account_id
                                    AND sr.order_id = c.order_id
                                    AND sr.attempt_id = c.attempt_id
                                    AND sr.state IN ('Funded', 'Applying', 'Applied')
                              )
                          )
                      )
                      OR (
                          c.manual_receipt_id IS NOT NULL
                          AND (
                              EXISTS (
                                  SELECT FROM public.payment_fulfilments pf
                                  WHERE pf.account_id = c.account_id
                                    AND pf.order_id = c.order_id
                                    AND pf.manual_receipt_id = c.manual_receipt_id
                              )
                              OR EXISTS (
                                  SELECT FROM public.capacity_increases ci
                                  WHERE ci.account_id = c.account_id
                                    AND ci.order_id = c.order_id
                                    AND ci.receipt_id = c.manual_receipt_id
                                    AND ci.state = 'Applied'
                              )
                              OR EXISTS (
                                  SELECT FROM public.scheduled_capacity_reductions sr
                                  WHERE sr.account_id = c.account_id
                                    AND sr.order_id = c.order_id
                                    AND sr.receipt_id = c.manual_receipt_id
                                    AND sr.state IN ('Funded', 'Applying', 'Applied')
                              )
                          )
                      )
                  )
              )
              AND NOT (
                  d.disposition = 'RefundReviewPending'
                  AND c.attempt_id IS NOT NULL
                  AND EXISTS (
                      SELECT FROM public.verified_payments v
                      WHERE v.account_id = c.account_id
                        AND v.order_id = c.order_id
                        AND v.attempt_id = c.attempt_id
                        AND v.provider_id = c.provider_id
                        AND v.provider_account_id = c.receiving_account_id
                        AND v.environment = c.environment
                        AND v.provider_payment_reference = c.provider_payment_reference
                  )
                  AND EXISTS (
                      SELECT FROM public.refund_approvals ra
                      JOIN public.refund_work rw ON rw.reservation_id = ra.reservation_id
                      WHERE ra.account_id = c.account_id
                        AND ra.order_id = c.order_id
                        AND ra.attempt_id = c.attempt_id
                        AND rw.state = 'Confirmed'
                  )
              )
        ),
        settled_unmatched_cases AS (
            SELECT
                c.account_id,
                c.order_id,
                c.attempt_id,
                c.manual_receipt_id
            FROM public.unmatched_payments c
            JOIN public.payment_review_decisions d
                ON d.account_id = c.account_id AND d.case_id = c.case_id
            WHERE (p_caps & 6) <> 0
              AND (p_kind IS NULL OR p_kind IN ('PendingCapacity', 'DeliveryDeadLetter'))
              AND (p_account IS NULL OR c.account_id = p_account)
              AND (
                  d.disposition IN ('NoAccessDecisionRecorded', 'AcceptedTermsRecovered')
                  OR (
                      d.disposition = 'RefundReviewPending'
                      AND c.attempt_id IS NOT NULL
                      AND EXISTS (
                          SELECT FROM public.verified_payments v
                          WHERE v.account_id = c.account_id
                            AND v.order_id = c.order_id
                            AND v.attempt_id = c.attempt_id
                            AND v.provider_id = c.provider_id
                            AND v.provider_account_id = c.receiving_account_id
                            AND v.environment = c.environment
                            AND v.provider_payment_reference = c.provider_payment_reference
                      )
                      AND EXISTS (
                          SELECT FROM public.refund_approvals ra
                          JOIN public.refund_work rw ON rw.reservation_id = ra.reservation_id
                          WHERE ra.account_id = c.account_id
                            AND ra.order_id = c.order_id
                            AND ra.attempt_id = c.attempt_id
                            AND rw.state = 'Confirmed'
                      )
                  )
              )
        )
        """;

    private const string StaleAcknowledgementCtes = """
        restriction_decisions AS (
            SELECT
                r.id AS decision_id,
                r.account_id,
                r.shop_id AS scope_shop,
                r.mode,
                r.effective_at,
                r.customer_explanation,
                r.version,
                l.prior_revision,
                false AS is_release,
                r.recorded_at AS source_at
            FROM public.operational_restrictions r
            LEFT JOIN public.operational_restriction_releases l ON l.restriction_id = r.id
            WHERE (p_caps & 9) <> 0
              AND (p_kind IS NULL OR p_kind = 'StaleAcknowledgement')
              AND (p_account IS NULL OR r.account_id = p_account)
              AND l.prior_revision IS NULL
            UNION ALL
            SELECT
                l.id AS decision_id,
                r.account_id,
                r.shop_id AS scope_shop,
                r.mode,
                r.effective_at,
                r.customer_explanation,
                r.version,
                l.prior_revision,
                true AS is_release,
                l.released_at AS source_at
            FROM public.operational_restriction_releases l
            JOIN public.operational_restrictions r ON r.id = l.restriction_id
            WHERE (p_caps & 9) <> 0
              AND (p_kind IS NULL OR p_kind = 'StaleAcknowledgement')
              AND (p_account IS NULL OR l.account_id = p_account)
        ),
        restriction_publications AS (
            SELECT restriction_id AS decision_id, event_id
            FROM public.operational_restriction_deliveries
            WHERE (p_caps & 9) <> 0
              AND (p_kind IS NULL OR p_kind = 'StaleAcknowledgement')
              AND (p_account IS NULL OR account_id = p_account)
            UNION ALL
            SELECT release_id AS decision_id, event_id
            FROM public.operational_restriction_release_deliveries
            WHERE (p_caps & 9) <> 0
              AND (p_kind IS NULL OR p_kind = 'StaleAcknowledgement')
              AND (p_account IS NULL OR account_id = p_account)
        ),
        restriction_targets AS (
            SELECT
                p.decision_id,
                s.shop_id,
                s.affiliation_request_id AS affiliation_id,
                s.account_revision,
                s.shop_revision,
                s.event_id
            FROM restriction_publications p
            JOIN public.entitlement_snapshots s USING (event_id)
            JOIN public.current_shop_affiliations a
                ON a.account_id = s.account_id
               AND a.shop_id = s.shop_id
               AND a.request_id = s.affiliation_request_id
            UNION ALL
            SELECT
                d.decision_id,
                a.shop_id,
                a.request_id AS affiliation_id,
                0::bigint,
                0::bigint,
                NULL::uuid
            FROM restriction_decisions d
            JOIN public.current_shop_affiliations a ON a.account_id = d.account_id
            WHERE d.scope_shop IS NULL
              AND NOT d.is_release
              AND d.prior_revision IS NULL
              AND NOT EXISTS (
                  SELECT FROM restriction_publications p
                  JOIN public.entitlement_snapshots s USING (event_id)
                  WHERE p.decision_id = d.decision_id
                    AND s.affiliation_request_id = a.request_id
              )
        ),
        pending_restriction_decisions AS (
            SELECT
                d.decision_id,
                d.account_id,
                d.scope_shop,
                d.mode,
                d.is_release,
                d.source_at,
                t.shop_id,
                t.affiliation_id,
                t.event_id,
                t.account_revision AS target_account_revision,
                t.shop_revision AS target_shop_revision,
                coalesce(delivery.status, 'NotQueued') AS outbox_status,
                delivery.last_failure,
                coalesce(delivery.attempts, 0) AS attempts
            FROM restriction_decisions d
            JOIN restriction_targets t USING (decision_id)
            LEFT JOIN public.entitlement_outbox delivery ON delivery.event_id = t.event_id
            LEFT JOIN LATERAL (
                SELECT (ack.body->>'appliedAt')::timestamptz AS applied_at
                FROM public.entitlement_snapshots s
                JOIN public.entitlement_messages m USING (event_id)
                JOIN public.entitlement_merchant_inbox i
                    ON i.event_id = s.event_id
                   AND i.kind = 'Acknowledgement'
                   AND i.account_id = s.account_id
                CROSS JOIN LATERAL (SELECT convert_from(i.payload, 'UTF8')::jsonb AS body) ack
                CROSS JOIN LATERAL (
                    SELECT
                        convert_from(m.payload, 'UTF8')::jsonb -> (CASE WHEN d.scope_shop IS NULL THEN 'account' ELSE 'shop' END) AS scope,
                        CASE WHEN d.scope_shop IS NULL THEN s.account_revision ELSE s.shop_revision END AS revision
                ) wire
                WHERE s.account_id = d.account_id
                  AND s.shop_id = t.shop_id
                  AND s.affiliation_request_id = t.affiliation_id
                  AND s.account_revision >= t.account_revision
                  AND s.shop_revision >= t.shop_revision
                  AND ack.body->>'disposition' = 'Applied'
                  AND wire.revision = CASE
                      WHEN d.scope_shop IS NULL THEN (ack.body->>'appliedAccountRevision')::bigint
                      ELSE (ack.body->>'appliedShopRevision')::bigint
                  END
                  AND CASE
                      WHEN d.is_release THEN coalesce(
                          (wire.scope->>'releasedRevision')::bigint,
                          (wire.scope->>'previousReleaseRevision')::bigint) >= d.prior_revision
                      ELSE wire.scope->'suspension'->>'mode' = d.mode
                          AND (wire.scope->'suspension'->>'effectiveAt')::timestamptz = d.effective_at
                          AND wire.scope->'suspension'->>'customerExplanation' = d.customer_explanation
                          AND (d.prior_revision IS NULL OR wire.revision <= d.prior_revision)
                          AND NOT EXISTS (
                              SELECT FROM public.operational_restrictions prior
                              JOIN public.operational_restriction_releases pl ON pl.restriction_id = prior.id
                              WHERE prior.account_id = d.account_id
                                AND prior.shop_id IS NOT DISTINCT FROM d.scope_shop
                                AND prior.version < d.version
                                AND wire.revision <= pl.prior_revision + 1
                          )
                  END
                ORDER BY applied_at
                LIMIT 1
            ) confirmed ON true
            WHERE confirmed.applied_at IS NULL
        ),
        stale_restriction_rows AS (
            SELECT
                'StaleAcknowledgement'::text AS item_kind,
                CASE WHEN prd.is_release THEN 'ReleasePending'::text ELSE 'RestrictionPending'::text END AS sub_kind,
                prd.decision_id AS item_id,
                prd.account_id,
                prd.shop_id,
                prd.affiliation_id,
                NULL::uuid AS term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                prd.source_at,
                NULL::timestamptz AS expires_at,
                CASE
                    WHEN eff.outbox_status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview'::text
                    ELSE 'Pending'::text
                END AS status,
                prd.mode AS detail,
                NULL::text AS actor_guidance,
                CASE
                    WHEN eff.outbox_status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview'::text
                    ELSE 'SavedPendingAcknowledgement'::text
                END AS saved_state,
                coalesce(ls.account_revision, prd.target_account_revision) AS saved_account_revision,
                coalesce(ls.shop_revision, prd.target_shop_revision) AS saved_shop_revision,
                prd.source_at AS saved_at,
                sc.applied_account_revision,
                sc.applied_shop_revision,
                sc.merchant_applied_at,
                eff.event_id,
                CASE WHEN eff.event_id IS NOT NULL THEN 'Snapshot'::text ELSE NULL::text END AS message_kind,
                CASE WHEN eff.event_id IS NOT NULL THEN eff.outbox_status ELSE NULL::text END AS outbox_status,
                eff.last_failure AS failure_code,
                CASE WHEN eff.event_id IS NOT NULL THEN eff.attempts ELSE NULL::int END AS attempts,
                NULL::bigint AS generation,
                CASE
                    WHEN (p_caps & 13) = 0 THEN NULL::text
                    WHEN sd.devices IS NOT NULL THEN 'Observed'::text
                    ELSE 'Unavailable'::text
                END AS device_observation_state,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::int ELSE coalesce(sd.devices, 0) END AS observed_devices,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::int ELSE coalesce(sd.outstanding_permits, 0) END AS outstanding_permits,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.known_permit_end END AS known_permit_end,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_contact_at END AS last_contact_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_synchronized_at END AS last_synchronized_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_permit_issued_at END AS last_permit_issued_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.authority_verified_at END AS authority_verified_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::bigint ELSE sd.account_revision END AS permit_account_revision,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::bigint ELSE sd.shop_revision END AS permit_shop_revision,
                CASE
                    WHEN (p_caps & 13) = 0 THEN NULL::text
                    WHEN sd.devices IS NOT NULL THEN 'Unknown'::text
                    ELSE 'Unavailable'::text
                END AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'InspectRestriction'::text AS action_kind,
                prd.scope_shop AS action_shop_id,
                NULL::text AS action_focus
            FROM pending_restriction_decisions prd
            LEFT JOIN shop_latest ls
                ON ls.account_id = prd.account_id
               AND ls.shop_id = prd.shop_id
               AND ls.affiliation_id = prd.affiliation_id
            LEFT JOIN shop_confirmed sc
                ON sc.account_id = prd.account_id
               AND sc.shop_id = prd.shop_id
               AND sc.affiliation_id = prd.affiliation_id
            LEFT JOIN shop_devices sd
                ON sd.account_id = prd.account_id
               AND sd.shop_id = prd.shop_id
               AND sd.affiliation_id = prd.affiliation_id
            CROSS JOIN LATERAL (
                SELECT
                    coalesce(prd.event_id, ls.event_id) AS event_id,
                    CASE
                        WHEN prd.event_id IS NOT NULL THEN prd.outbox_status
                        ELSE coalesce(ls.outbox_status, 'NotQueued')
                    END AS outbox_status,
                    CASE WHEN prd.event_id IS NOT NULL THEN prd.last_failure ELSE ls.last_failure END AS last_failure,
                    CASE WHEN prd.event_id IS NOT NULL THEN prd.attempts ELSE coalesce(ls.attempts, 0) END AS attempts
            ) eff
            WHERE p_ack_age_minutes IS NULL
               OR prd.source_at <= p_evaluated_at - pg_catalog.make_interval(mins => p_ack_age_minutes)
        ),
        stale_ordinary_rows AS (
            SELECT
                'StaleAcknowledgement'::text AS item_kind,
                'OrdinarySnapshotPending'::text AS sub_kind,
                coalesce(earliest.event_id, ls.event_id) AS item_id,
                ls.account_id,
                ls.shop_id,
                ls.affiliation_id,
                NULL::uuid AS term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                coalesce(earliest.first_saved_at, ls.upstream_verified_at) AS source_at,
                NULL::timestamptz AS expires_at,
                CASE
                    WHEN ls.outbox_status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview'::text
                    ELSE 'Pending'::text
                END AS status,
                ls.last_failure AS detail,
                NULL::text AS actor_guidance,
                CASE
                    WHEN ls.outbox_status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview'::text
                    ELSE 'SavedPendingAcknowledgement'::text
                END AS saved_state,
                ls.account_revision AS saved_account_revision,
                ls.shop_revision AS saved_shop_revision,
                coalesce(earliest.first_saved_at, ls.upstream_verified_at) AS saved_at,
                sc.applied_account_revision,
                sc.applied_shop_revision,
                sc.merchant_applied_at,
                ls.event_id,
                'Snapshot'::text AS message_kind,
                ls.outbox_status,
                ls.last_failure AS failure_code,
                ls.attempts,
                NULL::bigint AS generation,
                CASE
                    WHEN (p_caps & 13) = 0 THEN NULL::text
                    WHEN sd.devices IS NOT NULL THEN 'Observed'::text
                    ELSE 'Unavailable'::text
                END AS device_observation_state,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::int ELSE coalesce(sd.devices, 0) END AS observed_devices,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::int ELSE coalesce(sd.outstanding_permits, 0) END AS outstanding_permits,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.known_permit_end END AS known_permit_end,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_contact_at END AS last_contact_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_synchronized_at END AS last_synchronized_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_permit_issued_at END AS last_permit_issued_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.authority_verified_at END AS authority_verified_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::bigint ELSE sd.account_revision END AS permit_account_revision,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::bigint ELSE sd.shop_revision END AS permit_shop_revision,
                CASE
                    WHEN (p_caps & 13) = 0 THEN NULL::text
                    WHEN sd.devices IS NOT NULL THEN 'Unknown'::text
                    ELSE 'Unavailable'::text
                END AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'InspectShopTimeline'::text AS action_kind,
                ls.shop_id AS action_shop_id,
                NULL::text AS action_focus
            FROM shop_latest ls
            LEFT JOIN shop_confirmed sc
                ON sc.account_id = ls.account_id
               AND sc.shop_id = ls.shop_id
               AND sc.affiliation_id = ls.affiliation_id
            LEFT JOIN shop_devices sd
                ON sd.account_id = ls.account_id
               AND sd.shop_id = ls.shop_id
               AND sd.affiliation_id = ls.affiliation_id
            LEFT JOIN LATERAL (
                SELECT
                    s.event_id,
                    (convert_from(m.payload, 'UTF8')::jsonb->'shop'->>'upstreamVerifiedAt')::timestamptz AS first_saved_at
                FROM public.entitlement_snapshots s
                JOIN public.entitlement_messages m ON m.event_id = s.event_id
                WHERE s.account_id = ls.account_id
                  AND s.shop_id = ls.shop_id
                  AND s.affiliation_request_id = ls.affiliation_id
                  AND (
                      s.shop_revision > coalesce(sc.applied_shop_revision, 0)
                      OR s.account_revision > coalesce(sc.applied_account_revision, 0)
                  )
                ORDER BY s.shop_revision ASC
                LIMIT 1
            ) earliest ON true
            WHERE (p_caps & 15) <> 0
              AND (p_kind IS NULL OR p_kind = 'StaleAcknowledgement')
              AND (
                  ls.outbox_status <> 'Applied'
                  OR sc.applied_account_revision IS NULL
                  OR sc.applied_account_revision < ls.account_revision
                  OR sc.applied_shop_revision < ls.shop_revision
              )
              AND NOT (
                  (p_caps & 9) <> 0
                  AND EXISTS (
                      SELECT FROM pending_restriction_decisions prd
                      WHERE prd.account_id = ls.account_id
                        AND prd.shop_id = ls.shop_id
                        AND prd.affiliation_id = ls.affiliation_id
                        AND (prd.event_id = ls.event_id OR prd.event_id IS NULL)
                  )
              )
              AND (
                  p_ack_age_minutes IS NULL
                  OR coalesce(earliest.first_saved_at, ls.upstream_verified_at)
                      <= p_evaluated_at - pg_catalog.make_interval(mins => p_ack_age_minutes)
              )
        ),
        stale_acknowledgement_rows AS (
            SELECT * FROM stale_restriction_rows
            UNION ALL
            SELECT * FROM stale_ordinary_rows
        )
        """;

    private const string EndingExceptionCtes = """
        ending_extended_trials AS (
            SELECT
                'EndingException'::text AS item_kind,
                'ExtendedTrial'::text AS sub_kind,
                latest.extension_id AS item_id,
                h.account_id,
                h.shop_id,
                a.request_id AS affiliation_id,
                h.term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                latest.recorded_at AS source_at,
                latest.ends_at AS expires_at,
                'Active'::text AS status,
                NULL::text AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                NULL::uuid AS event_id,
                NULL::text AS message_kind,
                NULL::text AS outbox_status,
                NULL::text AS failure_code,
                NULL::int AS attempts,
                latest.revision AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'ManageTrialExtension'::text AS action_kind,
                h.shop_id AS action_shop_id,
                'trial'::text AS action_focus
            FROM public.trial_history h
            JOIN public.current_shop_affiliations a
                ON a.account_id = h.account_id AND a.shop_id = h.shop_id
            JOIN LATERAL (
                SELECT e.extension_id, e.ends_at, e.recorded_at, e.revision
                FROM public.trial_extensions e
                WHERE e.account_id = h.account_id
                  AND e.shop_id = h.shop_id
                  AND e.term_id = h.term_id
                ORDER BY e.revision DESC
                LIMIT 1
            ) latest ON true
            WHERE (p_caps & 4) <> 0
              AND (p_kind IS NULL OR p_kind = 'EndingException')
              AND (p_account IS NULL OR h.account_id = p_account)
              AND a.term_id IS NULL
              AND h.starts_at <= p_evaluated_at
              AND p_evaluated_at < latest.ends_at
              AND (
                  p_ending_within_minutes IS NULL
                  OR latest.ends_at <= p_evaluated_at + pg_catalog.make_interval(mins => p_ending_within_minutes)
              )
              AND NOT EXISTS (
                  SELECT FROM public.payment_trial_conversions x
                  WHERE x.account_id = h.account_id
                    AND x.shop_id = h.shop_id
                    AND x.paid_starts_at <= p_evaluated_at
              )
              AND NOT EXISTS (
                  SELECT FROM public.active_operational_closure_targets ct
                  WHERE ct.account_id = a.account_id
                    AND ct.shop_id = a.shop_id
                    AND ct.affiliation_request_id = a.request_id
              )
        ),
        ending_complimentary_grants AS (
            SELECT
                'EndingException'::text AS item_kind,
                'ComplimentaryGrant'::text AS sub_kind,
                g.grant_id AS item_id,
                g.account_id,
                CASE WHEN active.shop_count = 1 THEN active.single_shop_id ELSE NULL::uuid END AS shop_id,
                CASE WHEN active.shop_count = 1 THEN active.single_affiliation_id ELSE NULL::uuid END AS affiliation_id,
                g.term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                active.shop_count AS affected_shop_count,
                g.recorded_at AS source_at,
                g.ends_at AS expires_at,
                'Active'::text AS status,
                g.coverage_mode AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                NULL::uuid AS event_id,
                NULL::text AS message_kind,
                NULL::text AS outbox_status,
                NULL::text AS failure_code,
                NULL::int AS attempts,
                g.granted_version AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'ManageComplimentaryGrant'::text AS action_kind,
                CASE WHEN active.shop_count = 1 THEN active.single_shop_id ELSE NULL::uuid END AS action_shop_id,
                'grant'::text AS action_focus
            FROM public.complimentary_grants g
            JOIN LATERAL (
                SELECT
                    count(*)::int AS shop_count,
                    min(l.shop_id::text)::uuid AS single_shop_id,
                    min(l.affiliation_request_id::text)::uuid AS single_affiliation_id
                FROM public.complimentary_grant_shops l
                JOIN public.current_shop_affiliations a
                    ON a.account_id = l.account_id
                   AND a.shop_id = l.shop_id
                   AND a.request_id = l.affiliation_request_id
                WHERE l.account_id = g.account_id
                  AND l.grant_id = g.grant_id
                  AND NOT EXISTS (
                      SELECT FROM public.active_operational_closure_targets ct
                      WHERE ct.account_id = a.account_id
                        AND ct.shop_id = a.shop_id
                        AND ct.affiliation_request_id = a.request_id
                  )
            ) active ON active.shop_count > 0
            WHERE (p_caps & 4) <> 0
              AND (p_kind IS NULL OR p_kind = 'EndingException')
              AND (p_account IS NULL OR g.account_id = p_account)
              AND g.starts_at <= p_evaluated_at
              AND p_evaluated_at < g.ends_at
              AND (
                  p_ending_within_minutes IS NULL
                  OR g.ends_at <= p_evaluated_at + pg_catalog.make_interval(mins => p_ending_within_minutes)
              )
              AND NOT EXISTS (
                  SELECT FROM public.paid_slot_handoffs h
                  WHERE h.account_id = g.account_id
                    AND h.courtesy_grant_id = g.grant_id
              )
        ),
        ending_courtesy_bridges AS (
            SELECT
                'EndingException'::text AS item_kind,
                'CourtesyBridge'::text AS sub_kind,
                h.handoff_id AS item_id,
                h.account_id,
                h.incoming_shop_id AS shop_id,
                h.incoming_affiliation_id AS affiliation_id,
                h.courtesy_term_id AS term_id,
                h.exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                h.recorded_at AS source_at,
                h.cutover_at AS expires_at,
                'Active'::text AS status,
                'CourtesyBridge'::text AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                NULL::uuid AS event_id,
                NULL::text AS message_kind,
                NULL::text AS outbox_status,
                NULL::text AS failure_code,
                NULL::int AS attempts,
                h.generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'ReviewCoverageException'::text AS action_kind,
                h.incoming_shop_id AS action_shop_id,
                NULL::text AS action_focus
            FROM public.paid_slot_handoffs h
            JOIN public.current_shop_affiliations a
                ON a.account_id = h.account_id
               AND a.shop_id = h.incoming_shop_id
               AND a.request_id = h.incoming_affiliation_id
            WHERE (p_caps & 4) <> 0
              AND (p_kind IS NULL OR p_kind = 'EndingException')
              AND (p_account IS NULL OR h.account_id = p_account)
              AND h.courtesy_grant_id IS NOT NULL
              AND h.courtesy_starts_at IS NOT NULL
              AND h.courtesy_starts_at <= p_evaluated_at
              AND p_evaluated_at < h.cutover_at
              AND (
                  p_ending_within_minutes IS NULL
                  OR h.cutover_at <= p_evaluated_at + pg_catalog.make_interval(mins => p_ending_within_minutes)
              )
              AND NOT EXISTS (
                  SELECT FROM public.active_operational_closure_targets ct
                  WHERE ct.account_id = a.account_id
                    AND ct.shop_id = a.shop_id
                    AND ct.affiliation_request_id = a.request_id
              )
        ),
        ending_exception_proposals AS (
            SELECT
                'EndingException'::text AS item_kind,
                'ReplacementExceptionProposal'::text AS sub_kind,
                ex.exception_id AS item_id,
                ex.account_id,
                ex.incoming_shop_id AS shop_id,
                ex.incoming_affiliation_id AS affiliation_id,
                ex.term_id,
                ex.exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                ex.created_at AS source_at,
                ex.expires_at,
                ex.state AS status,
                ex.overlap_disposition AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                NULL::uuid AS event_id,
                NULL::text AS message_kind,
                NULL::text AS outbox_status,
                NULL::text AS failure_code,
                NULL::int AS attempts,
                ex.proposal_revision AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'ReviewCoverageException'::text AS action_kind,
                ex.incoming_shop_id AS action_shop_id,
                NULL::text AS action_focus
            FROM public.coverage_replacement_exceptions ex
            JOIN public.current_shop_affiliations out_a
                ON out_a.account_id = ex.account_id
               AND out_a.shop_id = ex.outgoing_shop_id
               AND out_a.request_id = ex.outgoing_affiliation_id
            JOIN public.current_shop_affiliations in_a
                ON in_a.account_id = ex.account_id
               AND in_a.shop_id = ex.incoming_shop_id
               AND in_a.request_id = ex.incoming_affiliation_id
            WHERE (p_caps & 4) <> 0
              AND (p_kind IS NULL OR p_kind = 'EndingException')
              AND (p_account IS NULL OR ex.account_id = p_account)
              AND ex.state IN ('AwaitingConsents', 'ReadyForReview', 'Preparing', 'Consuming', 'Blocked', 'Aborting')
              AND ex.created_at <= p_evaluated_at
              AND p_evaluated_at < ex.expires_at
              AND (
                  p_ending_within_minutes IS NULL
                  OR ex.expires_at <= p_evaluated_at + pg_catalog.make_interval(mins => p_ending_within_minutes)
              )
              AND NOT EXISTS (
                  SELECT FROM public.active_operational_closure_targets ct
                  WHERE ct.account_id = ex.account_id
                    AND (
                        (ct.shop_id = out_a.shop_id AND ct.affiliation_request_id = out_a.request_id)
                        OR (ct.shop_id = in_a.shop_id AND ct.affiliation_request_id = in_a.request_id)
                    )
              )
        ),
        ending_exception_rows AS (
            SELECT * FROM ending_extended_trials
            UNION ALL
            SELECT * FROM ending_complimentary_grants
            UNION ALL
            SELECT * FROM ending_courtesy_bridges
            UNION ALL
            SELECT * FROM ending_exception_proposals
        )
        """;

    private const string PendingCapacityCtes = """
        pending_capacity_increases AS (
            SELECT
                'PendingCapacity'::text AS item_kind,
                'CapacityIncrease'::text AS sub_kind,
                ci.order_id AS item_id,
                ci.account_id,
                NULL::uuid AS shop_id,
                NULL::uuid AS affiliation_id,
                ci.term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                CASE WHEN (p_caps & 2) <> 0 THEN oc.case_id ELSE NULL::uuid END AS case_id,
                NULL::uuid AS recovery_id,
                ci.capacity AS affected_shop_count,
                coalesce(vp.verified_at, mr.verified_at, co.created_at) AS source_at,
                NULL::timestamptz AS expires_at,
                ci.state AS status,
                coalesce(ci.reason, oc.classification) AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                coalesce(ci.consume_event, ci.reserve_event) AS event_id,
                em.kind AS message_kind,
                eo.status AS outbox_status,
                eo.last_failure AS failure_code,
                eo.attempts,
                ci.target_revision AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN 'ReviewUnmatchedMoney'::text
                    ELSE 'InspectCapacity'::text
                END AS action_kind,
                NULL::uuid AS action_shop_id,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN NULL::text
                    ELSE 'capacity'::text
                END AS action_focus
            FROM public.capacity_increases ci
            JOIN public.checkout_orders co
                ON co.account_id = ci.account_id AND co.order_id = ci.order_id
            LEFT JOIN public.verified_payments vp
                ON ci.attempt_id IS NOT NULL AND vp.account_id = ci.account_id AND vp.attempt_id = ci.attempt_id
            LEFT JOIN public.manual_payment_receipts mr
                ON ci.receipt_id IS NOT NULL AND mr.account_id = ci.account_id AND mr.receipt_id = ci.receipt_id
            LEFT JOIN public.entitlement_outbox eo ON eo.event_id = coalesce(ci.consume_event, ci.reserve_event)
            LEFT JOIN public.entitlement_messages em ON em.event_id = coalesce(ci.consume_event, ci.reserve_event)
            LEFT JOIN LATERAL (
                SELECT c.case_id, c.classification
                FROM open_unmatched_cases c
                WHERE c.account_id = ci.account_id
                  AND c.order_id = ci.order_id
                  AND (
                      (ci.attempt_id IS NOT NULL AND c.attempt_id = ci.attempt_id)
                      OR (ci.receipt_id IS NOT NULL AND c.manual_receipt_id = ci.receipt_id)
                  )
                ORDER BY c.observed_at DESC, c.case_id DESC
                LIMIT 1
            ) oc ON true
            WHERE (p_caps & 6) <> 0
              AND (p_kind IS NULL OR p_kind = 'PendingCapacity')
              AND (p_account IS NULL OR ci.account_id = p_account)
              AND ci.state IN ('Pending', 'NeedsReview')
              AND NOT (
                  ci.state = 'NeedsReview'
                  AND EXISTS (
                      SELECT FROM settled_unmatched_cases sc
                      WHERE sc.account_id = ci.account_id
                        AND sc.order_id = ci.order_id
                        AND (
                            (ci.attempt_id IS NOT NULL AND sc.attempt_id = ci.attempt_id)
                            OR (ci.receipt_id IS NOT NULL AND sc.manual_receipt_id = ci.receipt_id)
                        )
                  )
              )
        ),
        pending_capacity_reductions AS (
            SELECT
                'PendingCapacity'::text AS item_kind,
                'ScheduledCapacityReduction'::text AS sub_kind,
                sr.schedule_id AS item_id,
                sr.account_id,
                NULL::uuid AS shop_id,
                NULL::uuid AS affiliation_id,
                sr.term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                CASE WHEN (p_caps & 2) <> 0 THEN oc.case_id ELSE NULL::uuid END AS case_id,
                NULL::uuid AS recovery_id,
                sr.retained_shop_count AS affected_shop_count,
                coalesce(sr.funded_at, sr.created_at) AS source_at,
                sr.effective_at AS expires_at,
                sr.state AS status,
                coalesce(sr.reason, oc.classification) AS detail,
                CASE
                    WHEN sr.state = 'NeedsResolution' THEN 'MerchantBillingOwner'::text
                    ELSE NULL::text
                END AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                coalesce(sr.consume_event, sr.reserve_event) AS event_id,
                em.kind AS message_kind,
                eo.status AS outbox_status,
                eo.last_failure AS failure_code,
                eo.attempts,
                sr.resolution_generation AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN 'ReviewUnmatchedMoney'::text
                    ELSE 'InspectCapacity'::text
                END AS action_kind,
                NULL::uuid AS action_shop_id,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN NULL::text
                    ELSE 'capacity'::text
                END AS action_focus
            FROM public.scheduled_capacity_reductions sr
            LEFT JOIN public.entitlement_outbox eo ON eo.event_id = coalesce(sr.consume_event, sr.reserve_event)
            LEFT JOIN public.entitlement_messages em ON em.event_id = coalesce(sr.consume_event, sr.reserve_event)
            LEFT JOIN LATERAL (
                SELECT c.case_id, c.classification
                FROM open_unmatched_cases c
                WHERE sr.order_id IS NOT NULL
                  AND c.account_id = sr.account_id
                  AND c.order_id = sr.order_id
                  AND (
                      (sr.attempt_id IS NOT NULL AND c.attempt_id = sr.attempt_id)
                      OR (sr.receipt_id IS NOT NULL AND c.manual_receipt_id = sr.receipt_id)
                  )
                ORDER BY c.observed_at DESC, c.case_id DESC
                LIMIT 1
            ) oc ON true
            WHERE (p_caps & 6) <> 0
              AND (p_kind IS NULL OR p_kind = 'PendingCapacity')
              AND (p_account IS NULL OR sr.account_id = p_account)
              AND sr.state IN ('Scheduled', 'Funded', 'Applying', 'NeedsResolution', 'NeedsReview')
              AND NOT (
                  sr.state = 'NeedsReview'
                  AND sr.order_id IS NOT NULL
                  AND EXISTS (
                      SELECT FROM settled_unmatched_cases sc
                      WHERE sc.account_id = sr.account_id
                        AND sc.order_id = sr.order_id
                        AND (
                            (sr.attempt_id IS NOT NULL AND sc.attempt_id = sr.attempt_id)
                            OR (sr.receipt_id IS NOT NULL AND sc.manual_receipt_id = sr.receipt_id)
                        )
                  )
              )
        ),
        pending_capacity_rows AS (
            SELECT * FROM pending_capacity_increases
            UNION ALL
            SELECT * FROM pending_capacity_reductions
        )
        """;

    private const string DeliveryDeadLetterCtes = """
        dead_letter_snapshots AS (
            SELECT
                'DeliveryDeadLetter'::text AS item_kind,
                CASE
                    WHEN rd.restriction_id IS NOT NULL OR rrd.release_id IS NOT NULL THEN 'RestrictionSnapshotDelivery'::text
                    ELSE 'SnapshotDelivery'::text
                END AS sub_kind,
                o.event_id AS item_id,
                o.account_id,
                s.shop_id,
                s.affiliation_request_id AS affiliation_id,
                NULL::uuid AS term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                (convert_from(m.payload, 'UTF8')::jsonb->'shop'->>'upstreamVerifiedAt')::timestamptz AS source_at,
                NULL::timestamptz AS expires_at,
                o.status,
                coalesce(
                    CASE
                        WHEN o.status = 'NeedsReview'
                             AND inbox_disp.disposition IN (
                                 'AffiliationUnresolved', 'MissingScope', 'InvalidAccountScope',
                                 'InvalidShopScope', 'ConflictingAccountScope', 'ConflictingShopScope',
                                 'InvalidAcknowledgement')
                            THEN inbox_disp.disposition
                        ELSE NULL::text
                    END,
                    o.last_failure,
                    CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'InvalidAcknowledgement'::text END
                ) AS detail,
                NULL::text AS actor_guidance,
                'NeedsReview'::text AS saved_state,
                s.account_revision AS saved_account_revision,
                s.shop_revision AS saved_shop_revision,
                (convert_from(m.payload, 'UTF8')::jsonb->'shop'->>'upstreamVerifiedAt')::timestamptz AS saved_at,
                sc.applied_account_revision,
                sc.applied_shop_revision,
                sc.merchant_applied_at,
                o.event_id,
                m.kind AS message_kind,
                o.status AS outbox_status,
                coalesce(
                    CASE
                        WHEN o.status = 'NeedsReview'
                             AND inbox_disp.disposition IN (
                                 'AffiliationUnresolved', 'MissingScope', 'InvalidAccountScope',
                                 'InvalidShopScope', 'ConflictingAccountScope', 'ConflictingShopScope',
                                 'InvalidAcknowledgement')
                            THEN inbox_disp.disposition
                        ELSE NULL::text
                    END,
                    o.last_failure,
                    CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'InvalidAcknowledgement'::text END
                ) AS failure_code,
                o.attempts,
                NULL::bigint AS generation,
                CASE
                    WHEN (p_caps & 13) = 0 THEN NULL::text
                    WHEN sd.devices IS NOT NULL THEN 'Observed'::text
                    ELSE 'Unavailable'::text
                END AS device_observation_state,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::int ELSE coalesce(sd.devices, 0) END AS observed_devices,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::int ELSE coalesce(sd.outstanding_permits, 0) END AS outstanding_permits,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.known_permit_end END AS known_permit_end,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_contact_at END AS last_contact_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_synchronized_at END AS last_synchronized_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.last_permit_issued_at END AS last_permit_issued_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::timestamptz ELSE sd.authority_verified_at END AS authority_verified_at,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::bigint ELSE sd.account_revision END AS permit_account_revision,
                CASE WHEN (p_caps & 13) = 0 THEN NULL::bigint ELSE sd.shop_revision END AS permit_shop_revision,
                CASE
                    WHEN (p_caps & 13) = 0 THEN NULL::text
                    WHEN sd.devices IS NOT NULL THEN 'Unknown'::text
                    ELSE 'Unavailable'::text
                END AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                CASE
                    WHEN rd.restriction_id IS NOT NULL OR rrd.release_id IS NOT NULL THEN 'InspectRestriction'::text
                    ELSE 'InspectShopTimeline'::text
                END AS action_kind,
                CASE
                    WHEN rd.restriction_id IS NOT NULL THEN r_restr.shop_id
                    WHEN rrd.release_id IS NOT NULL THEN r_rel.shop_id
                    ELSE s.shop_id
                END AS action_shop_id,
                NULL::text AS action_focus
            FROM public.entitlement_outbox o
            JOIN public.entitlement_messages m ON m.event_id = o.event_id AND m.kind = 'Snapshot'
            JOIN public.entitlement_snapshots s ON s.event_id = o.event_id
            JOIN public.current_shop_affiliations a
                ON a.account_id = s.account_id
               AND a.shop_id = s.shop_id
               AND a.request_id = s.affiliation_request_id
            LEFT JOIN shop_confirmed sc
                ON sc.account_id = s.account_id
               AND sc.shop_id = s.shop_id
               AND sc.affiliation_id = s.affiliation_request_id
            LEFT JOIN shop_devices sd
                ON sd.account_id = s.account_id
               AND sd.shop_id = s.shop_id
               AND sd.affiliation_id = s.affiliation_request_id
            LEFT JOIN public.operational_restriction_deliveries rd ON rd.event_id = o.event_id
            LEFT JOIN public.operational_restrictions r_restr ON r_restr.id = rd.restriction_id
            LEFT JOIN public.operational_restriction_releases r_restr_rel ON r_restr_rel.restriction_id = r_restr.id
            LEFT JOIN public.operational_restriction_release_deliveries rrd ON rrd.event_id = o.event_id
            LEFT JOIN public.operational_restriction_releases rel_row ON rel_row.id = rrd.release_id
            LEFT JOIN public.operational_restrictions r_rel ON r_rel.id = rel_row.restriction_id
            LEFT JOIN LATERAL (
                SELECT convert_from(i.payload, 'UTF8')::jsonb->>'disposition' AS disposition
                FROM public.entitlement_merchant_inbox i
                WHERE i.event_id = o.event_id AND i.account_id = o.account_id AND i.kind = 'Acknowledgement'
                LIMIT 1
            ) inbox_disp ON true
            WHERE (p_caps & 15) <> 0
              AND (p_kind IS NULL OR p_kind = 'DeliveryDeadLetter')
              AND (p_account IS NULL OR o.account_id = p_account)
              AND o.status IN ('DeadLetter', 'NeedsReview')
              AND (
                  sc.applied_account_revision IS NULL
                  OR sc.applied_account_revision < s.account_revision
                  OR sc.applied_shop_revision < s.shop_revision
              )
              AND NOT (rd.restriction_id IS NOT NULL AND r_restr_rel.prior_revision IS NOT NULL)
              AND (
                  CASE
                      WHEN rd.restriction_id IS NOT NULL OR rrd.release_id IS NOT NULL THEN (p_caps & 9) <> 0
                      ELSE (p_caps & 15) <> 0
                  END
              )
        ),
        dead_letter_capacity_commands AS (
            SELECT
                'DeliveryDeadLetter'::text AS item_kind,
                'CapacityCommandDelivery'::text AS sub_kind,
                o.event_id AS item_id,
                o.account_id,
                o.shop_id,
                NULL::uuid AS affiliation_id,
                ci.term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                CASE WHEN (p_caps & 2) <> 0 THEN oc.case_id ELSE NULL::uuid END AS case_id,
                NULL::uuid AS recovery_id,
                ci.capacity AS affected_shop_count,
                coalesce(vp.verified_at, mr.verified_at, co.created_at) AS source_at,
                NULL::timestamptz AS expires_at,
                o.status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                o.event_id,
                m.kind AS message_kind,
                o.status AS outbox_status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS failure_code,
                o.attempts,
                ci.target_revision AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN 'ReviewUnmatchedMoney'::text
                    ELSE 'InspectCapacity'::text
                END AS action_kind,
                NULL::uuid AS action_shop_id,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN NULL::text
                    ELSE 'capacity'::text
                END AS action_focus
            FROM public.entitlement_outbox o
            JOIN public.entitlement_messages m
                ON m.event_id = o.event_id AND m.kind IN ('CapacityReserve', 'CapacityConsume')
            JOIN public.capacity_increases ci
                ON ci.account_id = o.account_id
               AND (ci.reserve_event = o.event_id OR ci.consume_event = o.event_id)
            JOIN public.checkout_orders co
                ON co.account_id = ci.account_id AND co.order_id = ci.order_id
            LEFT JOIN public.verified_payments vp
                ON ci.attempt_id IS NOT NULL AND vp.account_id = ci.account_id AND vp.attempt_id = ci.attempt_id
            LEFT JOIN public.manual_payment_receipts mr
                ON ci.receipt_id IS NOT NULL AND mr.account_id = ci.account_id AND mr.receipt_id = ci.receipt_id
            LEFT JOIN LATERAL (
                SELECT c.case_id
                FROM open_unmatched_cases c
                WHERE c.account_id = ci.account_id
                  AND c.order_id = ci.order_id
                  AND (
                      (ci.attempt_id IS NOT NULL AND c.attempt_id = ci.attempt_id)
                      OR (ci.receipt_id IS NOT NULL AND c.manual_receipt_id = ci.receipt_id)
                  )
                ORDER BY c.observed_at DESC, c.case_id DESC
                LIMIT 1
            ) oc ON true
            WHERE (p_caps & 6) <> 0
              AND (p_kind IS NULL OR p_kind = 'DeliveryDeadLetter')
              AND (p_account IS NULL OR o.account_id = p_account)
              AND o.status IN ('DeadLetter', 'NeedsReview')
              AND ci.state IN ('Pending', 'NeedsReview')
              AND NOT (
                  ci.state = 'NeedsReview'
                  AND EXISTS (
                      SELECT FROM settled_unmatched_cases sc
                      WHERE sc.account_id = ci.account_id
                        AND sc.order_id = ci.order_id
                        AND (
                            (ci.attempt_id IS NOT NULL AND sc.attempt_id = ci.attempt_id)
                            OR (ci.receipt_id IS NOT NULL AND sc.manual_receipt_id = ci.receipt_id)
                        )
                  )
              )
        ),
        dead_letter_reduction_commands AS (
            SELECT
                'DeliveryDeadLetter'::text AS item_kind,
                'ReductionCommandDelivery'::text AS sub_kind,
                o.event_id AS item_id,
                o.account_id,
                o.shop_id,
                NULL::uuid AS affiliation_id,
                sr.term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                CASE WHEN (p_caps & 2) <> 0 THEN oc.case_id ELSE NULL::uuid END AS case_id,
                NULL::uuid AS recovery_id,
                sr.retained_shop_count AS affected_shop_count,
                coalesce(sr.funded_at, sr.created_at) AS source_at,
                sr.effective_at AS expires_at,
                o.status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS detail,
                CASE WHEN sr.state = 'NeedsResolution' THEN 'MerchantBillingOwner'::text ELSE NULL::text END AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                o.event_id,
                m.kind AS message_kind,
                o.status AS outbox_status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS failure_code,
                o.attempts,
                sr.resolution_generation AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN 'ReviewUnmatchedMoney'::text
                    ELSE 'InspectCapacity'::text
                END AS action_kind,
                NULL::uuid AS action_shop_id,
                CASE
                    WHEN (p_caps & 2) <> 0 AND oc.case_id IS NOT NULL THEN NULL::text
                    ELSE 'capacity'::text
                END AS action_focus
            FROM public.entitlement_outbox o
            JOIN public.entitlement_messages m
                ON m.event_id = o.event_id AND m.kind IN ('ReductionManifest', 'ReductionReserve', 'ReductionConsume')
            JOIN public.scheduled_capacity_reductions sr
                ON sr.account_id = o.account_id
               AND (
                   sr.reserve_event = o.event_id
                   OR sr.consume_event = o.event_id
                   OR (
                       m.kind = 'ReductionManifest'
                       AND sr.schedule_id = (convert_from(m.payload, 'UTF8')::jsonb->>'scheduleId')::uuid
                       AND (convert_from(m.payload, 'UTF8')::jsonb->>'generation')::bigint = sr.resolution_generation
                   )
               )
            LEFT JOIN LATERAL (
                SELECT c.case_id
                FROM open_unmatched_cases c
                WHERE sr.order_id IS NOT NULL
                  AND c.account_id = sr.account_id
                  AND c.order_id = sr.order_id
                  AND (
                      (sr.attempt_id IS NOT NULL AND c.attempt_id = sr.attempt_id)
                      OR (sr.receipt_id IS NOT NULL AND c.manual_receipt_id = sr.receipt_id)
                  )
                ORDER BY c.observed_at DESC, c.case_id DESC
                LIMIT 1
            ) oc ON true
            WHERE (p_caps & 6) <> 0
              AND (p_kind IS NULL OR p_kind = 'DeliveryDeadLetter')
              AND (p_account IS NULL OR o.account_id = p_account)
              AND o.status IN ('DeadLetter', 'NeedsReview')
              AND sr.state IN ('Scheduled', 'Funded', 'Applying', 'NeedsResolution', 'NeedsReview')
              AND NOT (
                  sr.state = 'NeedsReview'
                  AND sr.order_id IS NOT NULL
                  AND EXISTS (
                      SELECT FROM settled_unmatched_cases sc
                      WHERE sc.account_id = sr.account_id
                        AND sc.order_id = sr.order_id
                        AND (
                            (sr.attempt_id IS NOT NULL AND sc.attempt_id = sr.attempt_id)
                            OR (sr.receipt_id IS NOT NULL AND sc.manual_receipt_id = sr.receipt_id)
                        )
                  )
              )
        ),
        dead_letter_exception_commands AS (
            SELECT
                'DeliveryDeadLetter'::text AS item_kind,
                'CoverageExceptionCommandDelivery'::text AS sub_kind,
                o.event_id AS item_id,
                o.account_id,
                o.shop_id,
                NULL::uuid AS affiliation_id,
                ea.term_id,
                ea.exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                ea.decided_at AS source_at,
                ea.prepare_expires_at AS expires_at,
                o.status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                o.event_id,
                m.kind AS message_kind,
                o.status AS outbox_status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS failure_code,
                o.attempts,
                ea.generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'ReviewCoverageException'::text AS action_kind,
                o.shop_id AS action_shop_id,
                NULL::text AS action_focus
            FROM public.entitlement_outbox o
            JOIN public.entitlement_messages m
                ON m.event_id = o.event_id
               AND m.kind IN ('CoverageExceptionPrepare', 'CoverageExceptionConsume', 'CoverageExceptionAbort')
            JOIN public.coverage_replacement_exception_approvals ea
                ON ea.account_id = o.account_id
               AND (ea.prepare_event = o.event_id OR ea.consume_event = o.event_id OR ea.abort_event = o.event_id)
            WHERE (p_caps & 4) <> 0
              AND (p_kind IS NULL OR p_kind = 'DeliveryDeadLetter')
              AND (p_account IS NULL OR o.account_id = p_account)
              AND o.status IN ('DeadLetter', 'NeedsReview')
              AND ea.state NOT IN ('Applied', 'Aborted', 'Refused')
        ),
        dead_letter_transfer_commands AS (
            SELECT
                'DeliveryDeadLetter'::text AS item_kind,
                'CoverageTransferCommandDelivery'::text AS sub_kind,
                o.event_id AS item_id,
                o.account_id,
                tp.shop_id,
                tp.source_affiliation_id AS affiliation_id,
                tp.source_term_id AS term_id,
                NULL::uuid AS exception_id,
                tp.transfer_id,
                NULL::uuid AS case_id,
                NULL::uuid AS recovery_id,
                1::int AS affected_shop_count,
                coalesce(latest_prog.recorded_at, tp.created_at) AS source_at,
                tp.expires_at,
                o.status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                o.event_id,
                m.kind AS message_kind,
                o.status AS outbox_status,
                coalesce(o.last_failure, CASE WHEN o.status = 'DeadLetter' THEN 'DeliveryUnconfirmed'::text ELSE 'NeedsReview'::text END) AS failure_code,
                o.attempts,
                tp.proposal_revision AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                NULL::text AS recovery_reason,
                NULL::text AS recovery_verification,
                'ReviewCoverageTransfer'::text AS action_kind,
                tp.shop_id AS action_shop_id,
                NULL::text AS action_focus
            FROM public.entitlement_outbox o
            JOIN public.entitlement_messages m
                ON m.event_id = o.event_id
               AND m.kind IN ('TransferPrepare', 'TransferConsume', 'TransferAbort')
            JOIN public.coverage_transfer_proposals tp
                ON tp.source_account_id = o.account_id
               AND tp.transfer_id = (convert_from(m.payload, 'UTF8')::jsonb->>'transferId')::uuid
            LEFT JOIN LATERAL (
                SELECT p.state, p.recorded_at
                FROM public.coverage_transfer_progress p
                WHERE p.source_account_id = tp.source_account_id AND p.transfer_id = tp.transfer_id
                ORDER BY p.sequence DESC
                LIMIT 1
            ) latest_prog ON true
            WHERE (p_caps & 4) <> 0
              AND (p_kind IS NULL OR p_kind = 'DeliveryDeadLetter')
              AND (p_account IS NULL OR o.account_id = p_account)
              AND o.status IN ('DeadLetter', 'NeedsReview')
              AND tp.state <> 'Retired'
              AND coalesce(latest_prog.state, '') <> 'Applied'
        ),
        delivery_dead_letter_rows AS (
            SELECT * FROM dead_letter_snapshots
            UNION ALL
            SELECT * FROM dead_letter_capacity_commands
            UNION ALL
            SELECT * FROM dead_letter_reduction_commands
            UNION ALL
            SELECT * FROM dead_letter_exception_commands
            UNION ALL
            SELECT * FROM dead_letter_transfer_commands
        )
        """;

    private const string ReviewedRecoveryCte = """
        reviewed_recovery_rows AS (
            SELECT
                'ReviewedRecovery'::text AS item_kind,
                'ReviewedReset'::text AS sub_kind,
                ar.id AS item_id,
                NULL::uuid AS account_id,
                NULL::uuid AS shop_id,
                NULL::uuid AS affiliation_id,
                NULL::uuid AS term_id,
                NULL::uuid AS exception_id,
                NULL::uuid AS transfer_id,
                NULL::uuid AS case_id,
                ar.id AS recovery_id,
                0::int AS affected_shop_count,
                ar.started_at AS source_at,
                ar.grant_expires_at AS expires_at,
                'Open'::text AS status,
                CASE ar.reason
                    WHEN 1 THEN 'AuthenticatorLost'::text
                    WHEN 2 THEN 'RecoveryCodesLost'::text
                    WHEN 3 THEN 'SuspectedCompromise'::text
                    ELSE 'Unknown'::text
                END AS detail,
                NULL::text AS actor_guidance,
                NULL::text AS saved_state,
                NULL::bigint AS saved_account_revision,
                NULL::bigint AS saved_shop_revision,
                NULL::timestamptz AS saved_at,
                NULL::bigint AS applied_account_revision,
                NULL::bigint AS applied_shop_revision,
                NULL::timestamptz AS merchant_applied_at,
                NULL::uuid AS event_id,
                NULL::text AS message_kind,
                NULL::text AS outbox_status,
                NULL::text AS failure_code,
                NULL::int AS attempts,
                NULL::bigint AS generation,
                NULL::text AS device_observation_state,
                NULL::int AS observed_devices,
                NULL::int AS outstanding_permits,
                NULL::timestamptz AS known_permit_end,
                NULL::timestamptz AS last_contact_at,
                NULL::timestamptz AS last_synchronized_at,
                NULL::timestamptz AS last_permit_issued_at,
                NULL::timestamptz AS authority_verified_at,
                NULL::bigint AS permit_account_revision,
                NULL::bigint AS permit_shop_revision,
                NULL::text AS disconnected_queues,
                CASE ar.reason
                    WHEN 1 THEN 'AuthenticatorLost'::text
                    WHEN 2 THEN 'RecoveryCodesLost'::text
                    WHEN 3 THEN 'SuspectedCompromise'::text
                    ELSE 'Unknown'::text
                END AS recovery_reason,
                CASE ar.verification
                    WHEN 1 THEN 'VideoCall'::text
                    WHEN 2 THEN 'InPerson'::text
                    WHEN 3 THEN 'VerifiedCallback'::text
                    ELSE 'Unknown'::text
                END AS recovery_verification,
                'ReviewAdminRecovery'::text AS action_kind,
                NULL::uuid AS action_shop_id,
                NULL::text AS action_focus
            FROM public.admin_recoveries ar
            WHERE (p_caps & 16) <> 0
              AND p_account IS NULL
              AND (p_kind IS NULL OR p_kind = 'ReviewedRecovery')
              AND ar.kind = 2
              AND ar.redeemed_at IS NULL
              AND ar.retired_at IS NULL
              AND ar.grant_expires_at > p_credential_now
        )
        """;
}
