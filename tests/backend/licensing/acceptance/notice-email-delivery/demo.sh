# Sourced by the guarded disposable full-stack runner.
identifiers=()
for field in account other_account payer manager shop_owner staff foreign_user shop membership affiliation term; do
  uuid="$(uuidgen | tr '[:upper:]' '[:lower:]')"
  identifiers+=(-v "$field=$uuid")
  [[ "$field" != account ]] || account="$uuid"
  [[ "$field" != manager ]] || manager="$uuid"
done
openssl rand -hex 20 >"$scratch/password"
hash="$(bun -e 'console.log(await Bun.password.hash((await Bun.stdin.text()).trim(), {algorithm:"bcrypt",cost:10}))' <"$scratch/password")"
sql intelibill_dev "${identifiers[@]}" -v "hash=$hash" <"$fixture_dir/merchant.sql"
sql intelibill_licensing_dev "${identifiers[@]}" <"$fixture_dir/licensing.sql"
compose exec -T -e DOTNET_ENVIRONMENT=Development -e LicensingMigrationDatabase__Host=postgres \
  -e LicensingMigrationDatabase__Database=intelibill_licensing_dev \
  -e LicensingMigrationDatabase__Username=intelibill_licensing_migrator \
  -e LicensingMigrationDatabase__Password=intelibill_licensing_migrator_password \
  licensing-api dotnet Intelibill.Licensing.Api.dll bootstrap-admin prepare --verified-email operator@notice-email-delivery.test \
  --verification-reference notice-email-delivery-local --admin-origin "$admin_web" >"$scratch/proof"
export NOTICE_EMAIL_DELIVERY_ACCOUNT="$account" FOUNDATION_AUTHORITY_SCRATCH="$scratch" FOUNDATION_AUTHORITY_ADMIN_WEB="$admin_web" FOUNDATION_AUTHORITY_MAILPIT="$mailpit_ui"
tls_port="$(compose port backend 8443 | awk -F: '{print $NF}')"
export NOTICE_EMAIL_DELIVERY_MERCHANT="https://localhost:$tls_port" NOTICE_EMAIL_DELIVERY_LICENSING="$licensing_api" NOTICE_EMAIL_DELIVERY_EVIDENCE_DIR="$evidence"
python3 "$fixture_dir/confirm-contact.py"
for ((i=0; i<40; i++)); do
  scheduled="$(sql intelibill_licensing_dev -c "SELECT count(*) FROM notification_email_deliveries WHERE job_id IS NOT NULL")"
  [[ "$scheduled" -eq 20 ]] && break
  sleep 1
done
if [[ "$scheduled" -ne 20 ]]; then
  sql intelibill_licensing_dev -c "SELECT scope_kind, audience, threshold, count(*) FROM effective_notification_jobs GROUP BY 1,2,3"
  compose logs --no-color --tail=500 licensing-api backend \
    | rg -o 'Notice planning[^"]+|Stage":"[A-Za-z]+|SqlState":"[A-Z0-9]+|StatusCode":[0-9]{3}' \
    | sort | uniq -c || true
  fail "Planner queued $scheduled deliveries before the first threshold"
fi
# Stall just the simulated manager's finish transaction after the real positive SMTP reply.
# Killing the worker at this point leaves its earlier Sending transaction committed.
sql intelibill_licensing_dev -v "manager=$manager" <<'SQL'
CREATE TABLE fixture_crash_recipient(actor uuid);
INSERT INTO fixture_crash_recipient VALUES (:'manager');
CREATE FUNCTION fixture_hold_finish() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path TO pg_catalog AS $$
BEGIN
    IF NEW.state = 'SmtpAccepted' AND EXISTS (SELECT FROM public.notification_jobs j
        JOIN public.fixture_crash_recipient r ON r.actor = j.recipient_user_id WHERE j.id = NEW.job_id)
    THEN PERFORM pg_sleep(120); END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION fixture_hold_finish() FROM PUBLIC;
CREATE TRIGGER fixture_hold_finish BEFORE UPDATE ON notification_email_deliveries FOR EACH ROW EXECUTE FUNCTION fixture_hold_finish();
SQL
compose up -d --no-deps --force-recreate licensing-api >>"$evidence/restart.log" 2>&1
wait_for licensing-api healthy
for ((i=0; i<130; i++)); do
  held="$(sql intelibill_licensing_dev -c "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database()
    AND wait_event = 'PgSleep' AND usename = 'intelibill_licensing_app'")"
  [[ "$held" == 1 ]] && break
  sleep 1
done
[[ "$held" == 1 ]] || fail "The real SMTP acknowledgement did not reach the fixture crash boundary"
compose kill -s SIGKILL licensing-api >>"$evidence/restart.log" 2>&1
# Release this fixture's deliberately sleeping backend after its client process has died.
sql intelibill_licensing_dev -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = current_database()
  AND usename = 'intelibill_licensing_app' AND wait_event = 'PgSleep'" >/dev/null
sql intelibill_licensing_dev -c 'DROP TRIGGER fixture_hold_finish ON notification_email_deliveries; DROP FUNCTION fixture_hold_finish();'
compose up -d --no-deps licensing-api >>"$evidence/restart.log" 2>&1
wait_for licensing-api healthy
for ((i=0; i<75; i++)); do
  outcomes="$(sql intelibill_licensing_dev -c "
    SELECT count(*) FILTER (WHERE state='SmtpAccepted'), count(*) FILTER (WHERE state='Uncertain')
    FROM notification_email_deliveries WHERE job_id IS NOT NULL")"
  [[ "$outcomes" == "3|1" ]] && break
  sleep 1
done
[[ "$outcomes" == "3|1" ]] || fail "Expected three acknowledged and one uncertain reminder, observed $outcomes"
pass "Three SMTP acceptances and one uncertain reminder after process loss"
(
  cd src/frontend/licensing
  export NODE_PATH="$PWD/node_modules"
  bun x playwright test --config ../../../tests/backend/licensing/browser/playwright.notice-email-delivery.config.ts
)
if [[ "${OPERATIONS_RECONCILIATION_COMPOSE:-0}" == "1" ]]; then
  obs="$evidence/operations-reconciliation-operator.json"
  [[ -s "$obs" ]] || fail "Missing OperationsReconciliation Compose browser observations at $obs"
  operations_reconciliation_account="$(jq -er '.accountId' "$obs")"
  operations_reconciliation_control="$(jq -er '.zeroReceiptControlAccountId' "$obs")"
  operations_reconciliation_order="$(jq -er '.orderId' "$obs")"
  operations_reconciliation_attempt="$(jq -er '.attemptId' "$obs")"
  operations_reconciliation_paise="$(jq -er '.verifiedGrossPaise' "$obs")"
  operations_reconciliation_shops="$(jq -er '.coveredShopCount' "$obs")"
  operations_reconciliation_policy="$(jq -er '.invoiceIssuancePolicyStatus' "$obs")"
  operations_reconciliation_missing_status="$(jq -er '.missingInvoiceStatus' "$obs")"

  sql_row="$(sql intelibill_licensing_dev -F $'\t' \
    -v "acct=$operations_reconciliation_account" -v "ctrl=$operations_reconciliation_control" -v "ord=$operations_reconciliation_order" -v "att=$operations_reconciliation_attempt" \
    -v "pol=$operations_reconciliation_policy" -v "mis=$operations_reconciliation_missing_status" <<'SQL'
SELECT
    v.account_id,
    v.order_id,
    v.attempt_id,
    v.amount_paise,
    v.currency,
    v.provider_id,
    v.environment,
    v.configuration_version,
    (SELECT count(DISTINCT s.shop_id) FROM public.payment_fulfilment_shops s
     WHERE s.account_id = v.account_id AND s.order_id = v.order_id),
    (SELECT count(*) FROM public.payment_confirmations c
     WHERE c.account_id = v.account_id AND c.order_id = v.order_id),
    (SELECT count(*) FROM public.billing_document_versions d
     WHERE d.account_id = v.account_id AND d.order_id = v.order_id),
    (SELECT count(*) FROM public.verified_payments cv
     WHERE cv.account_id = :'ctrl'),
    (SELECT count(*) FROM public.refund_observations o
     WHERE o.outcome = 'Confirmed'),
    :'pol',
    :'mis'
FROM public.verified_payments v
WHERE v.account_id = :'acct' AND v.order_id = :'ord' AND v.attempt_id = :'att';
SQL
  )"
  [[ -n "$sql_row" ]] || fail "OperationsReconciliation verified_payments row missing for account=$operations_reconciliation_account order=$operations_reconciliation_order"
  {
    printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' \
      account_id order_id attempt_id amount_paise currency provider_id environment configuration_version \
      distinct_shops confirmations documents control_receipts confirmed_refunds invoice_policy_status missing_invoice_status
    printf '%s\n' "$sql_row"
  } >"$evidence/operations-reconciliation-postgres.tsv"

  IFS=$'\t' read -r r_acct r_ord r_att r_paise r_cur r_prov r_env r_cfg r_shops r_conf r_docs r_ctrl r_ref r_pol r_mis <<<"$sql_row"
  [[ "$r_acct" == "$operations_reconciliation_account" && "$r_ord" == "$operations_reconciliation_order" && "$r_att" == "$operations_reconciliation_attempt" ]] \
    || fail "OperationsReconciliation SQL identity mismatch: $sql_row"
  [[ "$r_paise" == "$operations_reconciliation_paise" && "$r_cur" == "INR" ]] \
    || fail "OperationsReconciliation SQL money mismatch: expected ${operations_reconciliation_paise} INR, observed ${r_paise} ${r_cur}"
  [[ "$r_prov" == "development-simulator" && "$r_env" == "Development" && -n "$r_cfg" ]] \
    || fail "OperationsReconciliation SQL provider pin mismatch: ${r_prov}/${r_env}/${r_cfg}"
  [[ "$r_shops" == "$operations_reconciliation_shops" && "$r_shops" == "2" ]] \
    || fail "OperationsReconciliation SQL covered shop count mismatch: expected 2, observed ${r_shops}"
  [[ "$r_conf" -ge 1 && "$r_docs" == "0" && "$r_ctrl" == "0" && "$r_ref" == "0" ]] \
    || fail "OperationsReconciliation SQL reconciliation counts unexpected: conf=${r_conf} docs=${r_docs} ctrl=${r_ctrl} ref=${r_ref}"
  [[ "$r_pol" == "NotConfigured" && "$r_mis" == "TargetNotConfigured" ]] \
    || fail "OperationsReconciliation invoice issuance policy gap unexpected: ${r_pol}/${r_mis}"
  pass "OperationsReconciliation Compose multi-shop checkout, money report, missing-invoice destination and PostgreSQL reconciliation verified"
fi
