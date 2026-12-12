# Dev Infrastructure

OpenTofu for `dev`, the only Azure environment (synthetic test data in one resource group). Use the OpenTofu version pinned in [`.opentofu-version`](.opentofu-version). Design, identities and invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md).

Real `tfvars`, state and saved plans never go in Git.

Dev references the `new-relic-api-key` Key Vault secret by default for Merchant API telemetry (`Intelibill.Api.Dev`, minimum level `Information`). Populate the secret out of band before deploying; set `new_relic_api_key_secret_name = null` only for initial placeholder provisioning.

## Local checks

Run from the repository root:

```bash
tofu -chdir=.tofu/envs/dev init -backend=false
tofu -chdir=.tofu/envs/dev test
bash .github/scripts/test-delivery-contracts.sh
bash .tofu/scripts/tests/check-container-app-egress.test.sh
bash .tofu/scripts/tests/guard-dev-egress-plan.test.sh
```

To initialize against remote state:

```bash
tofu -chdir=.tofu/envs/dev init \
  -backend-config="subscription_id=$AZURE_SUBSCRIPTION_ID" \
  -backend-config="resource_group_name=$AZURE_RESOURCE_GROUP" \
  -backend-config="storage_account_name=$AZURE_STATE_STORAGE_ACCOUNT_NAME"
```

## Workflows and GitHub configuration

See `.github/workflows/infra-plan.yml`, `deploy-dev.yml`, `build.yml`, and `oidc-smoke-test.yml` for triggers and repository/environment variable bindings.

- Both `dev-infra` (`AZURE_CLIENT_ID_INFRA`) and `dev` (`AZURE_CLIENT_ID_DEPLOY`) GitHub environments require reviewers; federated identities trust only those environments, pull requests, and `main`.
- Both deployment actions (`apply-dev-infrastructure` and `deploy-dev-apps`) no-op until `RELEASE_DEPLOYMENTS_ENABLED` is `true`.

## Publish and deploy the applications

1. Merge to `main` (or trigger **Build** manually for the first release) so **Build** publishes changed stacks and records digests.
2. If infrastructure changed, run **Infra and App Deployment** (`apply-dev-infrastructure`) and approve **dev-infra**. The run aborts if an app's latest revision is not ready or its image changes between plan and apply.
3. Run **Infra and App Deployment** (`deploy-dev-apps`) and tick the apps to deploy (`GHCR_PUBLIC=true` with selected GHCR packages public):
   - Each ticked app automatically resolves its latest verified image digest from successful `main` **Build** runs (even if an unchanged stack came from an earlier Build); unticked apps keep their current image, so deploy an API and its web app together when a change spans both.
   - Ticking an API runs its migrations and runtime-grant checks first. Failed rollouts attempt image rollback, but migrations never roll back.
   - The `dev` environment always requires reviewer approval; the job summary lists each resolved digest, source Build run, and commit diff before you approve **dev**.

Public smoke checks do not sign in; exercise sign-in, mail, and signed API-to-API calls manually when touched.

## First deployment

For a new subscription or resource group. Keep `RELEASE_DEPLOYMENTS_ENABLED` off until step 8 passes.

1. **Subscription.** Select the subscription explicitly, register required resource providers (both roots disable automatic registration), and verify Central India Container Apps quota.
2. **Bootstrap.** Copy `bootstrap/` without `backend.tf` to a private directory, populate `terraform.tfvars` from `terraform.tfvars.example` (import `azurerm_resource_group.shared` if pre-existing), and apply a reviewed plan. Restore `backend.tf` and run `tofu init -migrate-state` (`bootstrap.tfstate` in `tfstate`). Requires subscription `Owner` (or `Contributor` + `User Access Administrator`) plus `Storage Blob Data Contributor`.
3. **GitHub.** Configure the `dev-infra` and `dev` environments, reviewers, and workflow variables.
4. **Database first.** Initialize `envs/dev` with `enable_mail_delivery = false` and `enable_hsn_finder_secrets = false`. Apply `-target=module.database` with an empty firewall allowlist first, then apply the full root (apps start on placeholder images).
5. **Firewall.** Discover Container Apps outbound IPs and guard the plan before applying:

   ```bash
   advertised="$(.tofu/scripts/check-container-app-egress.sh --list-advertised \
     --environment dev --resource-group "$AZURE_RESOURCE_GROUP")"
   export TF_VAR_container_apps_outbound_ips
   TF_VAR_container_apps_outbound_ips="$(jq -c '.dev' <<<"$advertised")"
   tofu -chdir=.tofu/envs/dev plan -out=dev.tfplan
   .tofu/scripts/guard-dev-egress-plan.sh --plan-file .tofu/envs/dev/dev.tfplan \
     --resource-group "$AZURE_RESOURCE_GROUP" --postgres-server "$TOFU_DEV_POSTGRES_SERVER_NAME"
   ```

6. **Secrets.** Populate Key Vault secrets out of band, grant the Licensing API identity secret-scoped read access on the four shared SMTP secrets (OpenTofu grants `Key Vault Secrets User` on the Dev vault only to the Merchant API), then remove both `tfvars` overrides and re-apply:
   - Dev vault: `dotplus-smtp-host`, `dotplus-smtp-username`, `dotplus-smtp-password`, `dotplus-smtp-from-email` (feeding Merchant `Email__*` and Licensing `AdminMail__*`), `identity-mail-aes-key` (base64 32-byte `Identity__OutboxKey`), `hsn-service-api-key`, `hsn-ai-api-key` (plus `hsn-ai-endpoint` and `hsn-ai-model` unless set via `TOFU_DEV_HSN_AI_*` variables), `hsn-gst-indiacos-api-key`, and `hsn-gst-gstinapi-api-key`.
   - Licensing Console vault (`intellibill-ring1-lic-kv`): two independent base64 32-byte keys (`console-mfa-v1`, `console-session-signing`), plus Razorpay Test Mode keys (`razorpay-test-key-id`, `razorpay-test-key-secret`).

   ```bash
   vault_id="$(tofu -chdir=.tofu/envs/dev output -json key_vault | jq -r .id)"
   principal="$(tofu -chdir=.tofu/envs/dev output -json licensing | jq -r .identities.app.principal_id)"
   for name in dotplus-smtp-host dotplus-smtp-username dotplus-smtp-password dotplus-smtp-from-email; do
     az role assignment create --role "Key Vault Secrets User" --assignee-object-id "$principal" \
       --assignee-principal-type ServicePrincipal --scope "$vault_id/secrets/$name"
   done
   ```
7. **Database roles.** As the Entra administrator, run [bootstrap-environment-databases.sql](../scripts/db/bootstrap-environment-databases.sql) using `app_dev_oid`/`mig_dev_oid` (`tofu output -json identities`) and `lic_app_dev_oid`/`lic_mig_dev_oid` (`tofu output -json licensing`):
   - Pass the exact principal name Azure returns — PostgreSQL can shorten long Entra names.
   - Connect with `psql` using an Entra access token (`az account get-access-token --resource https://ossrdbms-aad.database.windows.net --query accessToken -o tsv`), because password sign-in is disabled.
   - Remove any temporary operator firewall rule afterwards. A client IP missing from `allowed_ip_rules` manifests as a **connection time-out**, not a refusal.
8. **Pre-release checks.** From inside the Container Apps environment, verify each of the four DB identities signs into its own database and is refused by the other, internal HTTPS origins answer, each API signs with its vault keys, and a second Licensing API start reads a file written to its persistent key share.
9. **First release.** Enable `RELEASE_DEPLOYMENTS_ENABLED` and deploy per [Publish and deploy the applications](#publish-and-deploy-the-applications). After migrations finish, run [bootstrap-environment-databases.sql](../scripts/db/bootstrap-environment-databases.sql) a **second time** with `-v post_migration=true`, run [verify-dev-runtime-isolation.sql](../scripts/db/verify-dev-runtime-isolation.sql) as each runtime API identity, bootstrap the [first provider owner](../src/backend/licensing/README.md#first-provider-owner), and verify [signed channels](../docs/licensing-rollout.md#signed-channels) both ways.

## Operations

- **Licence enforcement switch.** Setting `Licensing__EnforcementEnabled` (`envs/dev/peer-signing.tf`) to `"false"` pauses activation of further shops without unlocking already-enforced shops ([licensing rollout](../docs/licensing-rollout.md#grants-ingress-and-switches)).
- **Catalogue publication.** `CataloguePublication__Mode = "Live"` confirms publication live in Provider Console with the Licensing Manager's enrolled TOTP code; no draft snapshot hashes are pinned in OpenTofu.
- **Audit WORM teardown, table rotator, and production lock.**
  - Azure exposes a `default` immutability policy on the `audit` container even before retention is enabled; OpenTofu updates it in place (`azapi_update_resource`), and removing the OpenTofu resource leaves the policy active in Azure. For an intentional Dev teardown of a nonempty `audit` container, delete the unlocked policy using its current ETag first.
  - Trigger the daily table rotator job on demand when tables need immediate creation or cleanup:

    ```bash
    az containerapp job start \
      --name intelibill-dev-audit-rotator \
      --resource-group "$AZURE_RESOURCE_GROUP"
    ```

  - **Production WORM lock (never in OpenTofu):** keep Dev unlocked so it stays rebuildable. In production, after setting `audit_retention_days = 2920` and verifying an append and read, lock the policy manually with its ETag (irreversible until all retention periods expire):

    ```bash
    etag="$(az storage container immutability-policy show \
      --account-name "$AUDIT_ACCOUNT" \
      --container-name audit \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --query etag -o tsv)"
    az storage container immutability-policy lock \
      --account-name "$AUDIT_ACCOUNT" \
      --container-name audit \
      --resource-group "$AZURE_RESOURCE_GROUP" \
      --if-match "$etag"
    ```

- **Firewall-only change.** Plan with `-target=module.database.azurerm_postgresql_flexible_server_firewall_rule.allowed` and inspect the saved plan for unintended dependency diffs.
- **Replacing the Container Apps environment.** Pause deployments, keep old egress IPs in `retained_container_apps_outbound_ips` alongside the new IPs until the new path is verified, then remove old rules in a reviewed plan.
