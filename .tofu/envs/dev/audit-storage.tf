# Merchant audit trail storage: WORM Blob archive (permanent system of record)
# and 7-day Azure Table search index.
#
# Kept in var.location (centralindia), beside the apps, with publicNetworkAccess
# enabled and no IP network rules (Change 4): Azure Storage ignores IP network
# rules for requests originating from the same Azure region, and Container Apps
# here has no VNet or private endpoint. Access relies solely on Entra ID and the
# least-privilege custom roles defined in .tofu/bootstrap/audit-roles.tf; shared
# keys and anonymous blob access are disabled.
#
# Dev has no prevent_destroy and leaves the WORM immutability policy unlocked
# with a 1-day retention so Dev stays rebuildable (Change 5). Locking the WORM
# policy is a manual production runbook step only, never managed by OpenTofu.
locals {
  audit_container_name = "audit"
  audit_table_prefix   = "audit"
  audit_blob_uri       = "https://${azapi_resource.audit_storage.name}.blob.core.windows.net"
  audit_table_uri      = "https://${azapi_resource.audit_storage.name}.table.core.windows.net"
  audit_ship_interval  = 15

  # Pinned multi-arch mcr.microsoft.com/azure-cli:2.94.1 digest (supports
  # `az login --identity --client-id` and `az storage table ... --auth-mode login`).
  audit_rotator_image = "mcr.microsoft.com/azure-cli@sha256:32a819682322c5479caff119b47bf5d74ee2c745f779220b719046560c37903a"

  audit_rotator_script = <<-EOT
    set -eu
    az login --identity --client-id "$AZURE_CLIENT_ID" --allow-no-subscriptions --only-show-errors >/dev/null
    python3 - <<'PY'
    import datetime, os, re, subprocess

    account = os.environ["AUDIT_ACCOUNT"]
    prefix = os.environ["AUDIT_TABLE_PREFIX"]
    retention_days = int(os.environ["AUDIT_TABLE_RETENTION_DAYS"])
    lead_days = int(os.environ["AUDIT_TABLE_LEAD_DAYS"])
    today = datetime.datetime.now(datetime.timezone.utc).date()

    for offset in range(lead_days + 1):
        day = (today + datetime.timedelta(days=offset)).strftime("%Y%m%d")
        name = f"{prefix}{day}"
        subprocess.run(
            [
                "az", "storage", "table", "create",
                "--account-name", account,
                "--name", name,
                "--auth-mode", "login",
                "--only-show-errors",
            ],
            check=True,
            stdout=subprocess.DEVNULL,
        )

    cutoff = today - datetime.timedelta(days=retention_days)
    listing = subprocess.run(
        [
            "az", "storage", "table", "list",
            "--account-name", account,
            "--auth-mode", "login",
            "--query", "[].name",
            "-o", "tsv",
            "--only-show-errors",
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    pattern = re.compile(rf"^{re.escape(prefix)}(\d{{8}})$")
    for raw_name in listing.stdout.splitlines():
        name = raw_name.strip()
        match = pattern.match(name)
        if not match:
            continue
        table_date = datetime.datetime.strptime(match.group(1), "%Y%m%d").date()
        if table_date < cutoff:
            subprocess.run(
                [
                    "az", "storage", "table", "delete",
                    "--account-name", account,
                    "--name", name,
                    "--auth-mode", "login",
                    "--only-show-errors",
                ],
                check=True,
                stdout=subprocess.DEVNULL,
            )
    PY
  EOT
}

resource "azapi_resource" "audit_storage" {
  type      = "Microsoft.Storage/storageAccounts@2025-08-01"
  name      = var.audit_storage_account_name
  parent_id = data.azurerm_resource_group.main.id
  location  = var.location
  tags      = { Environment = local.env, Purpose = "merchant-audit-trail" }

  body = {
    sku  = { name = var.audit_storage_replication }
    kind = "StorageV2"
    properties = {
      supportsHttpsTrafficOnly = true
      allowBlobPublicAccess    = false
      allowSharedKeyAccess     = false
      minimumTlsVersion        = "TLS1_2"
      publicNetworkAccess      = "Enabled"
    }
  }
}

resource "azapi_resource" "audit_container" {
  type      = "Microsoft.Storage/storageAccounts/blobServices/containers@2025-08-01"
  name      = local.audit_container_name
  parent_id = "${azapi_resource.audit_storage.id}/blobServices/default"

  body = {
    properties = {
      publicAccess = "None"
    }
  }
}

# Keep the policy if an earlier state tracked it at the original address.
removed {
  from = azapi_resource.audit_container_immutability

  lifecycle {
    destroy = false
  }
}

# Azure returns the default policy even when it is inactive, so update it in place.
# Intentionally unlocked here (no lock resource): a locked immutability policy
# can never be shortened or deleted and would block rebuilding Dev. Locking is a
# manual production runbook step only (see .tofu/README.md).
resource "azapi_update_resource" "audit_container_immutability" {
  type      = "Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2025-08-01"
  name      = "default"
  parent_id = azapi_resource.audit_container.id

  body = {
    properties = {
      immutabilityPeriodSinceCreationInDays = var.audit_retention_days
      allowProtectedAppendWrites            = true
    }
  }
}

data "azurerm_role_definition" "audit_writer" {
  name  = "Intelibill Audit Writer"
  scope = data.azurerm_subscription.current.id
}

data "azurerm_role_definition" "audit_table_rotator" {
  name  = "Intelibill Audit Table Rotator"
  scope = data.azurerm_subscription.current.id
}

resource "azurerm_user_assigned_identity" "audit_rotator" {
  name                = "id-audit-rotator-${local.env}"
  resource_group_name = data.azurerm_resource_group.main.name
  location            = var.location
}

resource "azurerm_role_assignment" "audit_api_writer" {
  scope              = azapi_resource.audit_storage.id
  role_definition_id = data.azurerm_role_definition.audit_writer.id
  principal_id       = module.workload_identities.identities.app.principal_id
}

resource "azurerm_role_assignment" "audit_table_rotator" {
  scope              = azapi_resource.audit_storage.id
  role_definition_id = data.azurerm_role_definition.audit_table_rotator.id
  principal_id       = azurerm_user_assigned_identity.audit_rotator.principal_id
}

# Scheduled job creating daily search tables ahead of time (today..+3 days) and
# deleting tables older than 8 days (7-day search window + 1-day grace). The
# deploy identity receives no role on this job because its image is digest-pinned
# in OpenTofu rather than released by deploy-dev.yml.
resource "azurerm_container_app_job" "audit_table_rotator" {
  name                         = "intelibill-${local.env}-audit-rotator"
  container_app_environment_id = module.environment_infrastructure.environment_id
  resource_group_name          = data.azurerm_resource_group.main.name
  location                     = var.location
  workload_profile_name        = "Consumption"
  replica_retry_limit          = 1
  replica_timeout_in_seconds   = 300

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.audit_rotator.id]
  }

  schedule_trigger_config {
    cron_expression          = "15 0,12 * * *"
    parallelism              = 1
    replica_completion_count = 1
  }

  template {
    container {
      name    = "audit-table-rotator"
      image   = local.audit_rotator_image
      cpu     = 0.25
      memory  = "0.5Gi"
      command = ["/bin/sh", "-c"]
      args    = [local.audit_rotator_script]

      env {
        name  = "AZURE_CLIENT_ID"
        value = azurerm_user_assigned_identity.audit_rotator.client_id
      }

      env {
        name  = "AUDIT_ACCOUNT"
        value = azapi_resource.audit_storage.name
      }

      env {
        name  = "AUDIT_TABLE_PREFIX"
        value = local.audit_table_prefix
      }

      env {
        name  = "AUDIT_TABLE_RETENTION_DAYS"
        value = "8"
      }

      env {
        name  = "AUDIT_TABLE_LEAD_DAYS"
        value = "3"
      }
    }
  }

  depends_on = [azurerm_role_assignment.audit_table_rotator]
}
