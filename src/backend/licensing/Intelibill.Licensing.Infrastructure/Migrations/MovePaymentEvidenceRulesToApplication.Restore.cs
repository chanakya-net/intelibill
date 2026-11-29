namespace Intelibill.Licensing.Infrastructure.Migrations;

public partial class MovePaymentEvidenceRulesToApplication
{
    /// <summary>
    /// The baseline payment evidence triggers, verbatim from <c>20261127074702_Baseline.sql</c>, recreated only by
    /// <c>Down</c>.
    /// </summary>
    private const string RestoreBaselineTriggers = """
            CREATE FUNCTION public.require_complete_manual_payment_receipt() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NEW.term_id IS NOT NULL AND NOT EXISTS (SELECT FROM public.payment_fulfilments f
                    WHERE f.account_id = NEW.account_id AND f.order_id = NEW.order_id AND f.manual_receipt_id = NEW.receipt_id
                        AND f.term_id = NEW.term_id) THEN
                    RAISE EXCEPTION 'Manual receipt fulfilment is incomplete' USING ERRCODE = '23514';
                END IF;
                RETURN NULL;
            END $$;

            CREATE CONSTRAINT TRIGGER manual_receipt_complete AFTER INSERT ON public.manual_payment_receipts DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.require_complete_manual_payment_receipt();

            CREATE FUNCTION public.guard_payment_attempt() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NOT EXISTS (SELECT FROM public.checkout_orders q
                    JOIN public.checkout_order_acceptances c ON c.account_id = q.account_id AND c.order_id = q.order_id
                    WHERE q.account_id = NEW.account_id AND q.order_id = NEW.order_id
                        AND ((q.term_id IS NULL AND q.snapshot->>'startRule' = 'Fulfilment')
                            OR (q.term_id IS NOT NULL AND (
                                (q.snapshot->>'startRule' = 'PriorPaidThrough' AND (q.snapshot->'reduction' IS NULL
                                    OR EXISTS (SELECT FROM public.scheduled_capacity_reductions r
                                        WHERE r.account_id = q.account_id AND r.term_id = q.term_id
                                            AND r.schedule_id = (q.snapshot->'reduction'->>'scheduleId')::uuid
                                            AND r.snapshot_hash = q.snapshot->'reduction'->>'scheduleHash'
                                            AND r.amount_paise = q.amount_paise AND r.state = 'Scheduled')))
                                OR q.snapshot->>'startRule' = 'CapacityIncrease' AND EXISTS (SELECT FROM public.capacity_change_quotes z
                                    WHERE z.account_id=q.account_id AND z.quote_id=q.order_id AND z.term_id=q.term_id
                                        AND z.snapshot_hash=q.snapshot->'increase'->>'quoteHash' AND z.amount_paise=q.amount_paise
                                        AND z.outcome='Payable' AND NEW.created_at < z.paid_through
                                        AND (NEW.provider_id, NEW.provider_account_id, NEW.environment, NEW.configuration_version) =
                                        (z.provider_id, z.provider_account_id, z.provider_environment, z.provider_configuration_version)
                                        AND coalesce(NEW.selection_revision,0)=z.routing_revision)
                                OR q.snapshot->>'startRule' = 'RestoredAccess' AND q.snapshot->'freshStart'->>'policy' = 'paid-fresh-start/1')))
                        AND q.amount_paise = NEW.amount_paise AND q.snapshot->>'currency' = NEW.currency
                        AND q.snapshot_hash = NEW.snapshot_hash AND NEW.created_at < q.expires_at) THEN
                    RAISE EXCEPTION 'Payment attempt must match its accepted order' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_payment_attempt BEFORE INSERT ON public.payment_attempts FOR EACH ROW EXECUTE FUNCTION public.guard_payment_attempt();

            CREATE FUNCTION public.guard_verified_payment() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NOT EXISTS (SELECT FROM public.payment_attempts a JOIN public.payment_attempt_sessions s USING (account_id, attempt_id)
                    WHERE a.account_id = NEW.account_id AND a.attempt_id = NEW.attempt_id AND a.order_id = NEW.order_id
                        AND a.provider_id = NEW.provider_id AND a.provider_account_id = NEW.provider_account_id
                        AND a.environment = NEW.environment AND a.configuration_version = NEW.configuration_version
                        AND a.amount_paise = NEW.amount_paise AND a.currency = NEW.currency) THEN
                    RAISE EXCEPTION 'Verified payment must equal its pinned attempt' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_verified_payment BEFORE INSERT ON public.verified_payments FOR EACH ROW EXECUTE FUNCTION public.guard_verified_payment();

            CREATE FUNCTION public.guard_payment_confirmation() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NEW.facts IS DISTINCT FROM public.payment_confirmation_snapshot(NEW.confirmation_id, NEW.account_id,
                    NEW.order_id, NEW.attempt_id, NEW.manual_receipt_id, NEW.issued_at, 'Verification') THEN
                    RAISE EXCEPTION 'Confirmation must match verified receipt and accepted order' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_confirmation BEFORE INSERT ON public.payment_confirmations FOR EACH ROW EXECUTE FUNCTION public.guard_payment_confirmation();

            CREATE FUNCTION public.guard_manual_payment_receipt() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NOT EXISTS (SELECT FROM public.checkout_orders q JOIN public.checkout_order_acceptances a USING (account_id, order_id)
                    WHERE q.account_id = NEW.account_id AND q.order_id = NEW.order_id
                        AND ((q.term_id IS NULL AND q.snapshot->>'startRule' = 'Fulfilment')
                            OR (q.term_id IS NOT NULL AND (
                                (q.snapshot->>'startRule' = 'PriorPaidThrough' AND (q.snapshot->'reduction' IS NULL
                                    OR EXISTS (SELECT FROM public.scheduled_capacity_reductions r
                                        WHERE r.account_id = q.account_id AND r.term_id = q.term_id
                                            AND r.schedule_id = (q.snapshot->'reduction'->>'scheduleId')::uuid
                                            AND r.snapshot_hash = q.snapshot->'reduction'->>'scheduleHash'
                                            AND r.amount_paise = q.amount_paise)))
                                OR q.snapshot->>'startRule' = 'CapacityIncrease' AND EXISTS (SELECT FROM public.capacity_change_quotes z
                                    WHERE z.account_id=q.account_id AND z.quote_id=q.order_id AND z.term_id=q.term_id
                                        AND z.snapshot_hash=q.snapshot->'increase'->>'quoteHash' AND z.amount_paise=q.amount_paise
                                        AND z.outcome='Payable')
                                OR q.snapshot->>'startRule' = 'RestoredAccess' AND q.snapshot->'freshStart'->>'policy' = 'paid-fresh-start/1')))
                        AND q.amount_paise = NEW.amount_paise AND q.snapshot->>'currency' = NEW.currency
                        AND q.quote_revision = NEW.quote_revision AND q.snapshot_hash = NEW.snapshot_hash
                        AND a.accepted_at < q.expires_at) THEN
                    RAISE EXCEPTION 'Manual receipt must match the accepted order' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_manual_payment_receipt BEFORE INSERT ON public.manual_payment_receipts FOR EACH ROW EXECUTE FUNCTION public.guard_manual_payment_receipt();

            CREATE FUNCTION public.guard_unmatched_payment_source() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NEW.attempt_id IS NOT NULL AND NOT EXISTS (SELECT FROM public.payment_attempts a
                    WHERE a.account_id = NEW.account_id AND a.order_id = NEW.order_id AND a.attempt_id = NEW.attempt_id
                        AND a.amount_paise = NEW.expected_amount_paise AND a.currency = NEW.expected_currency) THEN
                    RAISE EXCEPTION 'Review evidence must match the original attempt' USING ERRCODE = '23514';
                END IF;
                IF NEW.manual_receipt_id IS NOT NULL AND NOT EXISTS (SELECT FROM public.manual_payment_receipts r
                    WHERE r.account_id = NEW.account_id AND r.order_id = NEW.order_id AND r.receipt_id = NEW.manual_receipt_id
                        AND (r.review_reason = NEW.classification OR r.review_reason='CapacityPending' AND EXISTS (SELECT FROM public.capacity_increases i
                WHERE i.account_id=r.account_id AND i.order_id=r.order_id AND i.receipt_id=r.receipt_id
                  AND i.state='NeedsReview' AND i.reason=NEW.classification)OR r.review_reason = 'ReductionPending' AND EXISTS (SELECT FROM public.scheduled_capacity_reductions s
                WHERE s.account_id = r.account_id AND s.order_id = r.order_id AND s.receipt_id = r.receipt_id
                    AND s.state = 'NeedsReview' AND s.reason = NEW.classification)) AND r.amount_paise = NEW.expected_amount_paise
                        AND r.amount_paise = NEW.observed_amount_paise AND r.currency = NEW.expected_currency
                        AND r.currency = NEW.observed_currency AND r.received_at = NEW.captured_at
                        AND r.verified_at = NEW.observed_at AND r.receiving_account_id = NEW.receiving_account_id
                        AND r.environment = NEW.environment AND r.configuration_version = NEW.configuration_version
                        AND NEW.provider_id = 'manual') THEN
                    RAISE EXCEPTION 'Review evidence must match the original manual receipt' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_unmatched_payment_source BEFORE INSERT ON public.unmatched_payments FOR EACH ROW EXECUTE FUNCTION public.guard_unmatched_payment_source();

            CREATE FUNCTION public.require_payment_review_recovery() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NEW.action = 'RecoverAcceptedTerms' AND NOT EXISTS (SELECT FROM public.unmatched_payments c
                    JOIN public.checkout_orders q USING (account_id, order_id)
                    JOIN public.payment_fulfilments f USING (account_id, order_id)
                    WHERE c.account_id = NEW.account_id AND c.case_id = NEW.case_id AND f.term_id = NEW.term_id
                        AND q.snapshot->>'sourceHash' = NEW.accepted_source_hash
                        AND c.classification IN ('CoverageChanged', 'RestorationPending')
                        AND c.attempt_id IS NOT DISTINCT FROM f.attempt_id
                        AND c.manual_receipt_id IS NOT DISTINCT FROM f.manual_receipt_id) THEN
                    RAISE EXCEPTION 'Reviewed recovery must fulfil the selected original receipt' USING ERRCODE = '23514';
                END IF;
                RETURN NULL;
            END $$;

            CREATE CONSTRAINT TRIGGER require_payment_review_recovery AFTER INSERT ON public.payment_review_decisions DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.require_payment_review_recovery();

            CREATE FUNCTION public.guard_payment_provider_selection() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                IF NEW.id <> OLD.id OR NEW.revision <> OLD.revision + 1 OR NOT EXISTS (
                    SELECT FROM public.payment_provider_selections e WHERE e.revision = NEW.revision
                        AND e.profile_id = NEW.profile_id AND e.pin = NEW.pin
                        AND coalesce(e.previous_pin, 'null'::jsonb) = coalesce(OLD.pin, 'null'::jsonb)) THEN
                    RAISE EXCEPTION 'An immutable selection audit is required' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_selection BEFORE UPDATE ON public.payment_provider_routing FOR EACH ROW EXECUTE FUNCTION public.guard_payment_provider_selection();
        """;
}
