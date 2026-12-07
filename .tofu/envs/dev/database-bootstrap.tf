locals {
  database_bootstrap_job = "intelibill-dev-db-bootstrap"
  # The reviewed merchant migration image supplies psql, curl, jq and the TLS trust store.
  migration_repository     = "ghcr.io/chanakya-net/intelibill/migrate"
  database_bootstrap_image = "${local.migration_repository}@sha256:f70d6ece0ef9b5ef2347500db18cfccb0f233131b9973da0b023517445c56ca5"
}

resource "azurerm_container_app_job" "database_bootstrap" {
  name                         = local.database_bootstrap_job
  container_app_environment_id = module.environment_infrastructure.environment_id
  resource_group_name          = data.azurerm_resource_group.main.name
  location                     = var.location
  workload_profile_name        = "Consumption"
  replica_retry_limit          = 1
  replica_timeout_in_seconds   = 300

  identity {
    type = "SystemAssigned"
  }

  manual_trigger_config {
    parallelism              = 1
    replica_completion_count = 1
  }

  template {
    container {
      name    = "bootstrap"
      image   = local.database_bootstrap_image
      cpu     = 0.5
      memory  = "1Gi"
      command = ["/bin/bash", "-ec"]
      args    = [file("${path.module}/../../scripts/bootstrap-dev-databases.sh")]

      dynamic "env" {
        for_each = {
          PGHOST             = module.database.fqdn
          PGUSER             = local.database_bootstrap_job
          APP_DEV_OID        = module.workload_identities.identities.app.principal_id
          MIG_DEV_OID        = module.workload_identities.identities.migrator.principal_id
          LIC_APP_DEV_OID    = module.licensing_identities.identities.app.principal_id
          LIC_MIG_DEV_OID    = module.licensing_identities.identities.migrator.principal_id
          BOOTSTRAP_SQL_GZIP = base64gzip(file("${path.module}/../../../scripts/db/bootstrap-environment-databases.sql"))
        }
        content {
          name  = env.key
          value = env.value
        }
      }
    }
  }
}

resource "azurerm_postgresql_flexible_server_active_directory_administrator" "database_bootstrap" {
  server_name         = module.database.server_name
  resource_group_name = data.azurerm_resource_group.main.name
  tenant_id           = data.azurerm_client_config.current.tenant_id
  object_id           = azurerm_container_app_job.database_bootstrap.identity[0].principal_id
  principal_name      = local.database_bootstrap_job
  principal_type      = "ServicePrincipal"
}
