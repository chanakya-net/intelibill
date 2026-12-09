# Dev Infrastructure

OpenTofu for `dev`, the only Azure environment. It holds synthetic test data, in one resource group. Use the
OpenTofu version in [`.opentofu-version`](.opentofu-version); the workflows use the same pin.

Design, identities and invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md).

| Path | Holds |
|---|---|
| `bootstrap/` | Resource group, state account and containers, GitHub identities and custom roles (deploy, audit writer, audit table rotator). Applied by an operator. |
| `envs/dev/` | PostgreSQL, Key Vaults, tenant-files blob storage, audit trail storage and table rotator job, workload identities, Container Apps and migration jobs. Applied by the workflow. |
| `modules/` | Components used by `envs/dev`. |
| `scripts/` | Outbound address discovery, the firewall plan guard and the live-settings guard the workflow runs. |

Real tfvars, state and saved plans never go in Git.

Dev sets the Merchant API's New Relic service name to `Intelibill.Api.Dev` and its minimum log level to
`Information` so the Dev dashboard receives successful request logs. Dev references the `new-relic-api-key`
Key Vault secret by default. Enter its value out of band before deploying. Set
`new_relic_api_key_secret_name = null` only for initial placeholder provisioning.

## Local checks

Run from the repository root.

```bash
tofu -chdir=.tofu/envs/dev init -backend=false
tofu -chdir=.tofu/envs/dev test
bash .github/scripts/test-delivery-contracts.sh
bash .tofu/scripts/tests/check-container-app-egress.test.sh
bash .tofu/scripts/tests/guard-dev-egress-plan.test.sh
```

To work against the real state, initialise with the target:

```bash
tofu -chdir=.tofu/envs/dev init \
  -backend-config="subscription_id=$AZURE_SUBSCRIPTION_ID" \
  -backend-config="resource_group_name=$AZURE_RESOURCE_GROUP" \
  -backend-config="storage_account_name=$AZURE_STATE_STORAGE_ACCOUNT_NAME"
```

## Workflows

| Workflow | Runs | Does |
|---|---|---|
| **Infrastructure Plan** (`infra-plan.yml`) | Same-repository PRs that touch `.tofu/` | Plans `envs/dev` with the read-only identity and posts the diff on the PR. |
| **Build** (`build.yml`) | PRs, `main` pushes, by hand | Builds, tests and scans images. On `main` it publishes the changed stacks and records their digests. Deploys nothing. |
| **Infra and App Deployment** (`deploy-dev.yml`), `apply-dev-infrastructure` | By hand | Plans `envs/dev`, waits for `dev-infra` approval when there are changes, then applies the reviewed plan. Changes no app image. |
| **Infra and App Deployment** (`deploy-dev.yml`), `deploy-dev-apps` | By hand | Deploys the ticked apps from one `main` Build run after `dev` approval. |
| **Dev OIDC smoke test** (`oidc-smoke-test.yml`) | By hand | Checks the plan identity can sign in and read the Dev state. |

Both deployment actions do nothing until `RELEASE_DEPLOYMENTS_ENABLED` is `true`.

### GitHub configuration

| Where | Variables |
|---|---|
| Repository | `AZURE_SUBSCRIPTION_ID`, `AZURE_TENANT_ID`, `AZURE_RESOURCE_GROUP`, `AZURE_STATE_STORAGE_ACCOUNT_NAME`, `AZURE_CLIENT_ID_PLAN` |
| Repository | `TOFU_DEV_POSTGRES_SERVER_NAME`, `TOFU_DEV_KEY_VAULT_NAME`, `TOFU_ADMIN_OBJECT_ID`, `TOFU_ADMIN_PRINCIPAL_NAME`, `TOFU_SECRET_OFFICER_OBJECT_IDS` |
| Repository, optional | `TOFU_DEV_HSN_AI_ENDPOINT`, `TOFU_DEV_HSN_AI_MODEL`: passed to the HSN finder as plain settings instead of vault secrets. |
| Repository, optional | `TOFU_DEV_GST_LOOKUP_PROVIDER` selects `IndiaCos` (default) or `GstinApi` for GST registration lookups. |
| Repository, switches | `RELEASE_DEPLOYMENTS_ENABLED`, `GHCR_PUBLIC` |
| Environment `dev-infra` | `AZURE_CLIENT_ID_INFRA` |
| Environment `dev` | `AZURE_CLIENT_ID_DEPLOY` |

Both environments need required reviewers. The identities trust only these environments, PRs and `main`.

## Publish and deploy the applications

1. Merge to `main`. **Build** publishes the changed stacks. For the first release, run **Build** by hand.
2. If the release needs infrastructure, run **Infra and App Deployment** with `apply-dev-infrastructure` first.
   Review the plan in the run summary and approve **dev-infra**. The run stops if an app's latest revision is not
   ready, or its image changes, between plan and apply; start a new run.
3. Run **Infra and App Deployment** with `deploy-dev-apps`, a successful `main` Build run as `images_run_id`, and
   the apps to deploy ticked. It needs `GHCR_PUBLIC=true`, with the selected GHCR packages public.
   - The run is refused when nothing is ticked or the build lacks a ticked app. A build holds only the stacks it
     changed.
   - Ticking an API runs its migrations first. Unticked apps keep their image, so deploy an API and its web app
     together when a change spans both.
   - When the build commit differs from the run's commit, the run links the comparison and a Dev reviewer must
     confirm.
4. Approve **dev**. The run migrates, checks runtime grants, updates the apps, then checks revisions and public
   routes. A failed rollout tries to restore the previous images; migrations are never rolled back.

The public checks do not sign in. After a release that touches sign-in, mail or signed calls between the APIs,
exercise them by hand.

## First deployment

For a new subscription or resource group. Keep `RELEASE_DEPLOYMENTS_ENABLED` off until step 8 passes.

1. **Subscription.** Select it explicitly. Register the resource providers the roots use (both disable automatic
   registration) and check the Container Apps quota in Central India.
2. **Bootstrap.** Copy `bootstrap/` without `backend.tf` to a private directory and fill in
   `terraform.tfvars.example`. If the resource group exists and no state tracks it, import it into
   `azurerm_resource_group.shared`. Apply a reviewed plan, then restore `backend.tf` and run
   `tofu init -migrate-state` as an operator with Storage Blob Data Contributor. The state is `bootstrap.tfstate` in
   `tfstate`. Bootstrap creates role assignments and a subscription-scoped role definition, so the operator needs
   Owner, or Contributor plus User Access Administrator, on the subscription.
3. **GitHub.** Create the `dev-infra` and `dev` environments and set the variables above.
4. **Database first.** Initialise `envs/dev` and fill in its `terraform.tfvars.example`, with
   `enable_mail_delivery = false` and `enable_hsn_finder_secrets = false`. Apply a reviewed plan targeting
   `module.database` with an empty firewall allowlist, then the rest of the root. The apps start on placeholder
   images.
5. **Firewall.** Feed the apps' outbound addresses to a plan and check it before applying:

   ```bash
   advertised="$(.tofu/scripts/check-container-app-egress.sh --list-advertised \
     --environment dev --resource-group "$AZURE_RESOURCE_GROUP")"
   export TF_VAR_container_apps_outbound_ips
   TF_VAR_container_apps_outbound_ips="$(jq -c '.dev' <<<"$advertised")"
   tofu -chdir=.tofu/envs/dev plan -out=dev.tfplan
   .tofu/scripts/guard-dev-egress-plan.sh --plan-file .tofu/envs/dev/dev.tfplan \
     --resource-group "$AZURE_RESOURCE_GROUP" --postgres-server "$TOFU_DEV_POSTGRES_SERVER_NAME"
   ```

6. **Secrets.** An authorised operator sets in the Dev vault:
   - the SMTP values and the Merchant outbox key ([mail setup](../docs/auth-email-setup.md#2-configure-azure-delivery-and-encrypted-mail-storage));
   - `hsn-ai-api-key` and `hsn-service-api-key`, plus `hsn-ai-endpoint` and `hsn-ai-model` unless the GitHub
     variables are set:

     ```bash
     kv="$TOFU_DEV_KEY_VAULT_NAME"
     openssl rand -base64 48 | tr -d '\n' | az keyvault secret set --vault-name "$kv" --name hsn-service-api-key --file /dev/stdin -o none
     printf 'Provider key: ' && read -rs key && printf '%s' "$key" |
       az keyvault secret set --vault-name "$kv" --name hsn-ai-api-key --file /dev/stdin -o none; unset key
     ```

   - `hsn-gst-indiacos-api-key` and `hsn-gst-gstinapi-api-key` hold the GST lookup provider credentials.

   And in the Licensing Console vault, two independently generated base64 32-byte keys: `console-mfa-v1` and
   `console-session-signing`. Then remove both tfvars overrides and apply.
7. **Database roles.** As the Entra administrator, run
   [the bootstrap script](../scripts/db/bootstrap-environment-databases.sql) with `app_dev_oid` and `mig_dev_oid`
   from `tofu output -json identities` and `lic_app_dev_oid` and `lic_mig_dev_oid` from
   `tofu output -json licensing`. Use the principal name Azure returns, since PostgreSQL can shorten long names, and
   remove any temporary operator firewall rule afterwards. Connect with `psql`: password sign-in is off, so the
   password is an Entra token
   (`az account get-access-token --resource https://ossrdbms-aad.database.windows.net --query accessToken -o tsv`).
   An address missing from `allowed_ip_rules` shows as a time-out, not a refusal.
8. **Check before the first release.** From the Container Apps environment: each of the four identities signs in to
   its own database and is refused by the other; the internal HTTPS origins answer; each API can sign with its own
   keys; a second Licensing API start reads a file the first wrote to its key share.
9. **First release.** Turn on `RELEASE_DEPLOYMENTS_ENABLED` and release as in [Publish and deploy the applications](#publish-and-deploy-the-applications). After the migrations, run the
   bootstrap script again with `-v post_migration=true`, and as each API identity run
   [the isolation probe](../scripts/db/verify-dev-runtime-isolation.sql). Then set up the
   [first provider owner](../src/backend/licensing/README.md#first-provider-owner), check an invitation reaches the
   Dev test inbox, and exercise signed calls both ways
   ([signed channels](../docs/licensing-rollout.md#signed-channels)).

## Operations

- **GST registration lookup.** Populate both GST provider secrets in the Dev vault before applying the Finder
  configuration. Run `apply-dev-infrastructure` before deploying the GST Info Finder image.
  To switch to GSTIN API, set `TOFU_DEV_GST_LOOKUP_PROVIDER` to `GstinApi` and apply the infrastructure again.
  The Finder uses the chosen provider for lookups and reads its credential from Key Vault.

- **Licence enforcement switch.** `envs/dev/peer-signing.tf` sets `Licensing__EnforcementEnabled = "true"` on the Dev
  Merchant API. Setting it to `"false"` and applying pauses activation of further shops without unlocking already-enforced
  shops (see [licensing rollout](../docs/licensing-rollout.md#grants-ingress-and-switches)).
- **Catalogue publication.** `envs/dev/licensing.tf` configures the Dev Licensing API with `CataloguePublication__Mode = "Live"`,
  its catalogue revision, price basis and accounting treatment reference. Publication approval is confirmed live in Provider
  Console with the Licensing Manager's enrolled TOTP authenticator code, so drafts do not need snapshot hashes registered
  in OpenTofu.
- **Razorpay checkout.** Before applying Dev infrastructure, populate `razorpay-test-key-id` and
  `razorpay-test-key-secret` in `intellibill-ring1-lic-kv` with the Razorpay Test Mode key pair. The licensing
  API reads the latest secret versions, so rotate both for the same Razorpay account and verify a new checkout
  after the revision picks them up. Dev checkout accepts full INR payments by net banking, UPI or card, up to
  ₹10,000 per order. Test with a Dev shop and verify both capture in Razorpay and applied access in Intelibill.
- **Tenant-files blob storage.** `envs/dev/tenant-files-storage.tf` provisions a private `StorageV2` (`Standard_LRS`)
  account (`tenant_files_storage_account_name`, defaulting to `intelibilldevfiles`) with anonymous and shared-key
  access disabled, an ARM-managed `tenant-files` container, and container-scoped `Storage Blob Data Contributor` for
  the Merchant API runtime identity only. Lifecycle rules delete `tenant-files/exports/` block blobs after 8 days and
  `tenant-files/tally-batches/` after 91 days; `tenant-files/gstr2b-imports/` has no auto-delete rule.
- **Merchant audit trail storage and table rotator.** `envs/dev/audit-storage.tf` provisions a separate `StorageV2`
  account (`audit_storage_account_name`, defaulting to `intelibilldevaudit`, `Standard_LRS` in Dev) in `centralindia`
  with shared keys and anonymous blob access disabled, a private `audit` container with an unlocked container-level
  WORM policy (`audit_retention_days`, `1` in Dev; `allowProtectedAppendWrites = true`), and a scheduled table rotator
  job (`intelibill-dev-audit-rotator`, running at `00:15` and `12:15` UTC).
  Azure exposes a `default` policy for the container before retention is enabled. OpenTofu updates it in place.
  For an intentional Dev teardown, an operator must remove the unlocked policy using its current ETag before deleting
  a nonempty `audit` container. Removing the OpenTofu update resource leaves the policy in Azure.
  - **Rollout order:** apply `.tofu/bootstrap` first to create the `Intelibill Audit Writer` and
    `Intelibill Audit Table Rotator` custom roles, then apply `envs/dev` to create the account and wire `Audit__*`
    settings, then deploy the Merchant API (`AuditOptions` validates on start).
  - **Manual rotator run:** if daily tables are missing or need immediate cleanup, start the job on demand:

    ```bash
    az containerapp job start \
      --name intelibill-dev-audit-rotator \
      --resource-group "$AZURE_RESOURCE_GROUP"
    ```

  - **Production WORM lock (never in OpenTofu):** keep Dev unlocked so it stays rebuildable. In production, after
    setting `audit_retention_days = 2920` (8 years) and verifying a test append and read, lock the container policy
    manually using its ETag:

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

    A locked policy cannot be shortened or deleted and prevents deleting the storage account until all retention
    periods expire.
- **Firewall-only change.** Plan with `-target=module.database.azurerm_postgresql_flexible_server_firewall_rule.allowed`
  and check the saved plan for changes to its dependencies.
- **Replacing the Container Apps environment.** Pause the deployment workflow. Keep the old addresses in
  `retained_container_apps_outbound_ips`, add the new ones, check the new path works, then remove the old rules in a
  reviewed plan.
- **Troubleshooting.** Azure Monitor resource metrics and the Container Apps live log stream.
