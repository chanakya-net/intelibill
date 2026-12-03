locals {
  licensing_database_name  = "intelibill_licensing_dev"
  licensing_name           = "intelibill-${local.env}-licensing"
  licensing_api_origin     = "https://${local.licensing_name}-api.internal.${module.environment_infrastructure.environment_default_domain}"
  licensing_console_origin = "https://${local.licensing_name}-web.${module.environment_infrastructure.environment_default_domain}"
  # Live mode matches a reviewed Dev draft by version ID and exact snapshot hash.
  licensing_catalogue_publication_environment = {
    "CataloguePublication__Mode"                         = "Live"
    "CataloguePublication__Revision"                     = "dev-catalogue-v2"
    "CataloguePublication__TrialTermsVersion"            = "Trial-v1"
    "CataloguePublication__CustomerTermsVersion"         = "1"
    "CataloguePublication__RefundPolicyVersion"          = "1"
    "CataloguePublication__PriceBasis"                   = "TaxInclusiveFinal"
    "CataloguePublication__AccountingTreatmentReference" = "dev-paid-plan-v1"
    "CataloguePublication__ApprovedSnapshots__01a22f84-de2b-70cf-92ad-4a217e1600a9" = (
      "36FEE9EE3769C65704ED74966251F6BB98581853FE699414D881E2FDF21B9E98"
    )
    "CataloguePublication__ApprovedSnapshots__01a2304a-7bce-750a-8b7d-40f177fbfc07" = (
      "38D53514A1BFF07312D5D4FFB419E0FB1DBEF64537B3FFEC7D6BD67BF4BCC765"
    )
  }

  licensing_app_specs = {
    api = {
      port      = 8080
      health    = "/health/live"
      readiness = "/health/ready"
      external  = false
      cpu       = 0.5
      memory    = "1Gi"
      environment = merge({
        ASPNETCORE_HTTP_PORTS                      = "8080"
        ASPNETCORE_ENVIRONMENT                     = "Production"
        HTTP_PORT                                  = "8080"
        AZURE_CLIENT_ID                            = module.licensing_identities.identities.app.client_id
        LicensingDatabase__Host                    = module.database.fqdn
        LicensingDatabase__Database                = local.licensing_database_name
        LicensingDatabase__Username                = module.licensing_identities.identities.app.name
        LicensingDatabase__UseEntraAuth            = "true"
        AdminConsole__PrivateOrigin                = local.licensing_api_origin
        AdminConsole__PublicOrigin                 = local.licensing_console_origin
        AdminMfa__ActiveKeyId                      = local.console_mfa_key_id
        AdminBootstrap__DataProtectionKeyDirectory = local.console_key_ring_directory
        # A pass plans only accounts with a committed change or a reminder about to fall due.
        Notifications__ChangeDriven = "true"
        # The pass itself is a database read; a minute is prompt enough for reminders planned days ahead.
        Notifications__IntervalMilliseconds = "60000"
        # Safety-net full sweep runs twice a day so missed triggers are still caught without hourly KV traffic.
        Notifications__SweepIntervalMinutes = "720"
      }, local.licensing_peer_environment, local.licensing_mail_environment, local.licensing_catalogue_publication_environment)
    }
    web = {
      port      = 4000
      health    = "/"
      readiness = "/"
      external  = true
      cpu       = 0.25
      memory    = "0.5Gi"
      environment = {
        HTTP_PORT           = "4000"
        PORT                = "4000"
        NODE_ENV            = "production"
        API_ORIGIN          = local.licensing_api_origin
        ADMIN_PUBLIC_ORIGIN = local.licensing_console_origin
      }
    }
  }
  licensing_migration_environment = {
    AZURE_CLIENT_ID                          = module.licensing_identities.identities.migrator.client_id
    LicensingMigrationDatabase__Host         = module.database.fqdn
    LicensingMigrationDatabase__Database     = local.licensing_database_name
    LicensingMigrationDatabase__Username     = module.licensing_identities.identities.migrator.name
    LicensingMigrationDatabase__UseEntraAuth = "true"
  }
}

module "licensing_identities" {
  source = "../../modules/workload-identities"

  env                 = local.env
  service_name        = "licensing"
  resource_group_name = data.azurerm_resource_group.main.name
  location            = var.location
}

resource "azurerm_container_app" "licensing" {
  for_each = local.licensing_app_specs

  name                         = "${local.licensing_name}-${each.key}"
  container_app_environment_id = module.environment_infrastructure.environment_id
  resource_group_name          = data.azurerm_resource_group.main.name
  revision_mode                = "Single"
  workload_profile_name        = "Consumption"

  dynamic "identity" {
    for_each = each.key == "api" ? [module.licensing_identities.identities.app.id] : []

    content {
      type         = "UserAssigned"
      identity_ids = [identity.value]
    }
  }

  dynamic "secret" {
    for_each = each.key == "api" ? local.licensing_secret_uris : {}

    content {
      name                = secret.key
      identity            = module.licensing_identities.identities.app.id
      key_vault_secret_id = secret.value
    }
  }

  ingress {
    external_enabled           = each.value.external
    allow_insecure_connections = false
    target_port                = each.value.port
    transport                  = "auto"

    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    # Licensing timers (reminders, entitlement verification, payment retries) have no inbound request to wake them.
    min_replicas = 1
    max_replicas = 1

    http_scale_rule {
      name                = "http-concurrency"
      concurrent_requests = "50"
    }

    dynamic "volume" {
      for_each = each.key == "api" ? [azapi_resource.licensing_keys_mount.name] : []

      content {
        name          = local.console_key_ring_name
        storage_type  = "AzureFile"
        storage_name  = volume.value
        mount_options = local.console_key_ring_options
      }
    }

    container {
      name   = each.key
      image  = lookup(local.deployed_app_images, "${local.licensing_name}-${each.key}", var.bootstrap_image)
      cpu    = each.value.cpu
      memory = each.value.memory

      dynamic "env" {
        for_each = each.value.environment

        content {
          name  = env.key
          value = env.value
        }
      }

      dynamic "env" {
        for_each = each.key == "api" ? local.licensing_secret_environment : {}

        content {
          name        = env.key
          secret_name = env.value
        }
      }

      dynamic "volume_mounts" {
        for_each = each.key == "api" ? [local.console_key_ring_name] : []

        content {
          name = volume_mounts.value
          path = local.console_key_ring_directory
        }
      }

      startup_probe {
        transport               = "HTTP"
        path                    = each.value.health
        port                    = each.value.port
        failure_count_threshold = 30
        interval_seconds        = 10
        timeout                 = 5
      }

      liveness_probe {
        transport               = "HTTP"
        path                    = each.value.health
        port                    = each.value.port
        failure_count_threshold = 3
        interval_seconds        = 10
        timeout                 = 5
      }

      readiness_probe {
        transport               = "HTTP"
        path                    = each.value.readiness
        port                    = each.value.port
        failure_count_threshold = 3
        interval_seconds        = 10
        timeout                 = 5
      }
    }
  }

  depends_on = [azurerm_role_assignment.licensing_console_secret]
}

resource "azurerm_container_app_job" "licensing_migrate" {
  name                         = "${local.licensing_name}-migrate"
  container_app_environment_id = module.environment_infrastructure.environment_id
  resource_group_name          = data.azurerm_resource_group.main.name
  location                     = var.location
  workload_profile_name        = "Consumption"
  replica_retry_limit          = 0
  replica_timeout_in_seconds   = 1800

  identity {
    type         = "UserAssigned"
    identity_ids = [module.licensing_identities.identities.migrator.id]
  }

  manual_trigger_config {
    parallelism              = 1
    replica_completion_count = 1
  }

  template {
    container {
      name   = "migrate"
      image  = var.bootstrap_image
      cpu    = 0.5
      memory = "1Gi"

      dynamic "env" {
        for_each = local.licensing_migration_environment

        content {
          name  = env.key
          value = env.value
        }
      }
    }
  }

  lifecycle {
    ignore_changes = [template[0].container[0].image]
  }
}

resource "azurerm_role_assignment" "licensing_deploy" {
  for_each = {
    api     = azurerm_container_app.licensing["api"].id
    web     = azurerm_container_app.licensing["web"].id
    migrate = azurerm_container_app_job.licensing_migrate.id
  }

  scope              = each.value
  role_definition_id = data.azurerm_role_definition.container_app_deployer.id
  principal_id       = data.azurerm_user_assigned_identity.deploy.principal_id
}

output "licensing" {
  description = "Licensing workload names, ingress and managed identities for database setup and release"
  value = {
    api = {
      name = azurerm_container_app.licensing["api"].name
      fqdn = azurerm_container_app.licensing["api"].ingress[0].fqdn
    }
    web = {
      name = azurerm_container_app.licensing["web"].name
      fqdn = azurerm_container_app.licensing["web"].ingress[0].fqdn
    }
    migration_job = azurerm_container_app_job.licensing_migrate.name
    database      = local.licensing_database_name
    identities    = module.licensing_identities.identities
  }
}
