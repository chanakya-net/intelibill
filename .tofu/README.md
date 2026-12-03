# Intelibill Azure Dev infrastructure

`dev` is the only deployment environment and uses synthetic test data.
OpenTofu manages it in one Azure resource group. PostgreSQL targets India
South Central (Hyderabad) through `postgres_location`. The resource group
and the other workloads target Central India.

Use the OpenTofu version recorded in [`.opentofu-version`](.opentofu-version)
for Dev. GitHub Actions uses the same pin for plans and applies.

| Path | Purpose |
|---|---|
| `bootstrap/` | Resource group, state account, state containers, GitHub identities and custom roles |
| `envs/dev/` | PostgreSQL, its start/stop schedule, Key Vault, workload identities, Container Apps and migration job |
| `modules/` | Reusable infrastructure components |
| `scripts/` | Dev outbound address discovery and PostgreSQL firewall plan verification |

## First deployment

1. Select the new Azure subscription explicitly and confirm the resource group,
   region, and available resource names. Register the providers used by the
   configuration before applying, including `Microsoft.Automation` for scheduled
   PostgreSQL. Check the Container Apps quota in Central India. Both roots disable
   automatic provider registration.
2. Copy the bootstrap root without `backend.tf` to a private working directory.
   Use `terraform.tfvars.example` to set the subscription, resource group,
   region, and state account. Preserve the current bootstrap state if it already
   tracks the group. If the group already exists and no state tracks it, import
   its resource ID into `azurerm_resource_group.shared` before planning.
3. Review the bootstrap plan, then apply the approved plan. Use an operator
   with Storage Blob Data Contributor access to migrate the bootstrap state.
   Restore the backend block in the same directory and run
   `tofu init -migrate-state` with the new resource group and storage account.
   The state key is `bootstrap.tfstate` in `tfstate`.
4. Set up the GitHub environment `dev` and its Azure identifiers. Keep automatic
   applies and deployments disabled until the initial dev infrastructure and
   database migration are verified.

   | Where | Variables |
   |---|---|
   | Repository | `AZURE_SUBSCRIPTION_ID`, `AZURE_TENANT_ID`, `AZURE_RESOURCE_GROUP`, `AZURE_STATE_STORAGE_ACCOUNT_NAME`, `AZURE_CLIENT_ID_PLAN` |
   | Repository | `TOFU_DEV_POSTGRES_SERVER_NAME`, `TOFU_DEV_KEY_VAULT_NAME`, `TOFU_ADMIN_OBJECT_ID`, `TOFU_ADMIN_PRINCIPAL_NAME`, `TOFU_SECRET_OFFICER_OBJECT_IDS` |
   | `dev` | `AZURE_CLIENT_ID_INFRA`, `AZURE_CLIENT_ID_DEPLOY` |

5. Initialize `envs/dev` with the same resource group and storage account.
   Use its `terraform.tfvars.example` to supply the new names and the Entra
   database administrator. For the first PostgreSQL-only deployment, save
   and review a plan targeting `module.database` with an empty firewall
   allowlist. Apply the saved plan. The Dev PostgreSQL server is named
   `intellibill-close-ring1-pg-hyd` and uses PostgreSQL 17 on B2s, a 32 GiB
   P4 disk, and seven days of backup retention. After PostgreSQL, review the
   Azure Automation schedule. On an existing environment, apply the
   `azurerm_role_definition.postgres_scheduler` bootstrap change before
   planning the Dev schedule. Provision the Merchant workload identities and
   Key Vault, then create the placeholder Container Apps workloads.
6. Pull the outbound IPs for the Merchant API, web and migration job and the
   Licensing API and migration job. Feed the combined set into the Dev plan
   and verify the saved plan before applying it. One apply manages the exact
   IP rules for both databases on the shared server.

   ```bash
   advertised="$(.tofu/scripts/check-container-app-egress.sh --list-advertised \
     --environment dev --resource-group "$AZURE_RESOURCE_GROUP")"
   export TF_VAR_container_apps_outbound_ips
   TF_VAR_container_apps_outbound_ips="$(jq -c '.dev' <<<"$advertised")"
   tofu -chdir=.tofu/envs/dev plan -out=dev.tfplan
   .tofu/scripts/guard-dev-egress-plan.sh --plan-file .tofu/envs/dev/dev.tfplan \
     --resource-group "$AZURE_RESOURCE_GROUP" --postgres-server "$TOFU_DEV_POSTGRES_SERVER_NAME"
   ```

   For a firewall-only apply, plan with
   `-target=module.database.azurerm_postgresql_flexible_server_firewall_rule.allowed`
   and review the saved plan for changes to its dependencies before applying it.

7. Configure [Dev email delivery](../docs/auth-email-setup.md#2-configure-azure-delivery-and-encrypted-mail-storage)
   for both APIs before deploying their images. Store the SMTP values and
   Merchant outbox encryption key in Key Vault, and grant the runtime identities
   access as described in the mail setup. For first-time placeholder provisioning,
   set `enable_mail_delivery = false` in local Dev tfvars until the secrets and
   grants are ready. Then remove that override to attach the vault references.
8. Bootstrap the Dev Merchant and Licensing PostgreSQL roles and pre-migration
   grants as its Entra admin using [the database script](../scripts/db/bootstrap-environment-databases.sql).
   Pass the Merchant object IDs as `app_dev_oid` and `mig_dev_oid` from
   `tofu output -json identities`. Pass the Licensing object IDs as
   `lic_app_dev_oid` and `lic_mig_dev_oid` from `tofu output -json licensing`.
   Check the principal name returned by Azure before connecting as the
   administrator because PostgreSQL can shorten long Entra user names.
   Use a temporary exact operator firewall rule when needed and remove it after
   use. Verify token sign-in and database isolation for all four identities from
   the Dev Container Apps environment. After both migration jobs succeed, repeat
   the same bootstrap command with `-v post_migration=true`. Each service's
   transaction checks its runtime ACLs before committing. Log in as each API
   identity and run [the rollback-only isolation probe](../scripts/db/verify-dev-runtime-isolation.sql)
   in its database. Check that each identity's login to the peer database is refused.
9. Configure the internal API HTTPS origins and signing trust before deploying
   real images. The Dev root creates one entitlement key per API and distinct
   Merchant keys for delegated billing, affiliation consent and trial consent.
   Each API identity has crypto access at its own named keys. `peer_api_environment`
   renders the runtime variables from the Container Apps DNS suffix and the Key
   Vault key versions and public PEMs. Private key material stays in Key Vault.
   The Merchant API also receives the JWT public PEM as `Jwt__ValidationPublicKeys__<version>`.
   Verify HTTPS and signing access. See
   [entitlement delivery](../docs/licensing-entitlement-delivery.md) for the
   signed-message checks once the real images run.
10. Prepare Provider Console authentication before publishing the Licensing API
    image. Dev configures the Console's public HTTPS origin and both workloads
    use the same private Licensing API origin. The Dev root creates a dedicated
    Standard vault and gives the Licensing API identity read access to the two
    named Console secrets. Use an
    authorized operator to set `console-mfa-v1` and `console-session-signing` in
    that vault to two independently generated base64-encoded 32-byte keys before
    applying the API revision. The repository supplies versionless references.
    The Licensing API mounts the dedicated `licensing-keys` Azure Files share at
    `/var/lib/intelibill/licensing-keys`. The environment identity authenticates
    by SMB OAuth and the mount maps writes to the API's non-root user. Verify a
    second container start can read a file written by the first before bootstrapping
    the owner. After these checks, deploy the app digests, verify both APIs, web
    apps and signed requests, then bootstrap the first owner. See
    [Provider Console setup](../src/backend/licensing/README.md#first-provider-owner).

11. Prepare the HSN finder before applying its secret references. Use an authorized operator to set five secrets in the Dev vault: `hsn-ai-endpoint`, `hsn-ai-api-key` and `hsn-ai-model` (the OpenAI-compatible provider), `hsn-service-api-key` (a random shared key; the HSN finder accepts it and the Merchant API sends it) and `hsn-service-base-url` (the URL the Merchant API calls, normally the internal origin that `tofu output -json hsn_finder` reports). The repository holds only the names. For first-time placeholder provisioning set `enable_hsn_finder_secrets = false` in local Dev tfvars, then remove the override. A changed value reaches a running app after a restart.

    ```bash
    kv="$TOFU_DEV_KEY_VAULT_NAME"
    domain="$(az containerapp env show -g "$AZURE_RESOURCE_GROUP" -n intelibill-dev-env --query properties.defaultDomain -o tsv)"
    az keyvault secret set --vault-name "$kv" --name hsn-ai-endpoint --value "https://api.openai.com/v1" -o none
    az keyvault secret set --vault-name "$kv" --name hsn-ai-model --value "<model>" -o none
    az keyvault secret set --vault-name "$kv" --name hsn-service-base-url \
      --value "https://intelibill-dev-hsn-finder.internal.$domain" -o none
    openssl rand -base64 48 | tr -d '\n' | az keyvault secret set --vault-name "$kv" --name hsn-service-api-key --file /dev/stdin -o none
    printf 'Provider key: ' && read -rs key && printf '%s' "$key" |
      az keyvault secret set --vault-name "$kv" --name hsn-ai-api-key --file /dev/stdin -o none; unset key
    ```

The Dev Licensing API approves the initial `Trial-v1` policy and the saved
`Multi-Shop-5` plan. The paid draft uses version `1` for customer terms and
refund policy, `TaxInclusiveFinal` prices, and the Dev accounting reference
`dev-paid-plan-v1`. For a new or changed draft, review its exact terms and
register the version ID and snapshot hash in `envs/dev/licensing.tf` before
preparing its publication preview.

Both backend roots accept the target as explicit init arguments.

```bash
tofu -chdir=.tofu/envs/dev init \
  -backend-config="subscription_id=$AZURE_SUBSCRIPTION_ID" \
  -backend-config="resource_group_name=$AZURE_RESOURCE_GROUP" \
  -backend-config="storage_account_name=$AZURE_STATE_STORAGE_ACCOUNT_NAME"
```

## Routine automation

### Licensing infrastructure

The Dev root adds `intelibill_licensing_dev` on the existing PostgreSQL server
and provisions separate Licensing API and migration identities. The Provider
Console, internal API and manual migration job reuse the existing Central
India Container Apps environment. Use `tofu output -json licensing` to read
their names, endpoints and identity IDs.

For an existing placeholder rollout, target only the new Licensing resources
and the new database. The database access stage must include Licensing's
outbound addresses in the shared server firewall review. The API and migration
job use their own managed identities for Entra authentication. Bootstrap their
per-database roles and grants before replacing the placeholders with application
images. See the
[Licensing rollout guide](../docs/licensing-rollout.md) for the service contracts.

### Dev operations

Dev web and API start on demand and scale to zero after a 60-minute idle
cooldown. The Licensing API keeps one replica so its deadline timers run
without inbound traffic. Use Azure Monitor resource metrics and the Container Apps live log
stream for Dev troubleshooting.

- **Dev PostgreSQL** starts daily at 10:00 AM IST and stops daily at 1:30 AM IST
  through Azure Automation. DB-dependent requests need a ready server, including
  during morning startup. Check **Jobs** in the `intelibill-dev-postgres`
  Automation account and the PostgreSQL server's state in Azure. The runbook
  also accepts `status` to check the server through its managed identity.
- **Infrastructure Plan** previews the dev root on same-repository PRs with
  the read-only plan identity. Configure the state account to activate the job.
- For a Container Apps environment replacement, pause automatic applies.
  Retain the prior exact outbound IPs while the new workloads are provisioned,
  add the newly advertised addresses, verify readiness on the new path, then
  remove retired rules in a reviewed plan.

### Publish and deploy the applications

Two workflows release the applications, both run from `main`:

| Workflow | Run | What it does |
|---|---|---|
| **Build** (`build.yml`) | pull requests, `main` pushes, or by hand | Builds, tests and scans images. On `main` it publishes them and records their digests. Deploys nothing. |
| **Infra and App Deployment** (`deploy-dev.yml`), `apply-dev-infrastructure` | by hand | Plans Dev infrastructure and applies it after `dev-infra` approval. Changes no app image. |
| **Infra and App Deployment** (`deploy-dev.yml`), `deploy-dev-apps` | by hand | Deploys the ticked apps from one Build run to Dev after `dev` approval. |

1. Merge the release changes to `main` and enable both workflows if they were
   paused for the cutover. Run **Build** by hand for the first release. It
   publishes and scans the Merchant and Licensing API, web and
   migration images and the HSN finder image (part of the merchant stack) for
   Azure's `linux/amd64` workloads, then records the digests and the run ID.
   Routine `main` pushes publish each affected stack. Pull requests validate
   images locally on the runner.
2. If the release needs infrastructure changes, run **Infra and App
   Deployment** with the `apply-dev-infrastructure` action first. With
   `RELEASE_DEPLOYMENTS_ENABLED=true`, it previews Dev infrastructure and
   requests `dev-infra` approval when changes are present. The plan and apply
   jobs check live container images, SMTP references, the Merchant outbox key
   reference and the paused PostgreSQL stop schedule. Apply also verifies the
   reviewed plan digest and checks the firewall inventory. The plan reads
   deployed images directly from Azure. Start a fresh infrastructure review
   if an app's latest revision is still becoming ready or its image changes
   before apply. The run's **Summary** lists each changed resource; the full
   plan diff is the **Infrastructure Plan** comment on the pull request.
3. Make the selected GHCR packages public and set `GHCR_PUBLIC=true`. Use a
   successful **Build** run for the current `main` commit (a push or a manual
   run). Run **Infra and App Deployment** with the `deploy-dev-apps` action,
   that run as `images_run_id`, and tick the apps
   to deploy: Merchant API, Merchant web app, HSN finder, Licensing API and
   Provider Console. Ticking an API also runs its database migrations first.
   The run is refused when nothing is ticked or the build lacks a ticked app (a
   build contains only the stacks it changed). Apps you leave unticked keep
   their current image, so deploy an API and its web app together when a
   change spans both. The workflow validates the manifest and checks anonymous
   pulls of the selected digests before opening the `dev` approval.
4. Approve `dev` after the manifest and pull checks succeed.
   Azure starts the selected migration jobs with the published digests,
   reconciles and checks each runtime role as its migrator, then updates the
   ticked apps in a fixed order: Licensing API, HSN finder, Merchant API,
   Provider Console, Merchant web app. A stack whose API or web app changed is
   checked end to end through its web app. The workflow checks the expected active revisions,
   public routes and the Console's database-backed setup endpoint. If an app
   rollout fails, the workflow attempts to restore the previous app images.
   Database migrations are forward-only.
5. For the first release, exercise real signed calls in both directions.
   Complete Provider Console owner setup and MFA, then verify an invitation to
   the agreed Dev test inbox. The public HTTP smoke checks do not exercise
   those authenticated flows.

## Local checks

```bash
tofu -chdir=.tofu/envs/dev init -backend=false
tofu -chdir=.tofu/envs/dev test
bash .github/scripts/tests/workflow-contracts.test.sh
bash .tofu/scripts/tests/check-container-app-egress.test.sh
bash .tofu/scripts/tests/guard-dev-egress-plan.test.sh
bash .tofu/scripts/tests/guard-dev-live-settings.test.sh
```

Keep real tfvars, state and saved plans out of Git. See the
[Dev infrastructure architecture](architecture_doc/architecture.md).
