# GST Info Finder: the HSN code and GST registration service the Merchant API calls. It has
# no database, so it needs no PostgreSQL identity or firewall rule. The API keys
# are entered in the Dev vault out of band; the internal service URL is wired
# directly from local.hsn_finder_origin, and Ai__Endpoint / Ai__Model can be
# passed as plain env vars (via hsn_ai_endpoint / hsn_ai_model) to avoid
# unnecessary Key Vault secret polling.
locals {
  hsn_finder_name        = "intelibill-${local.env}-hsn-finder"
  hsn_finder_origin      = "https://${local.hsn_finder_name}.internal.${module.environment_infrastructure.environment_default_domain}"
  hsn_ai_endpoint_direct = var.hsn_ai_endpoint != null && trimspace(var.hsn_ai_endpoint) != "" ? trimspace(var.hsn_ai_endpoint) : null
  hsn_ai_model_direct    = var.hsn_ai_model != null && trimspace(var.hsn_ai_model) != "" ? trimspace(var.hsn_ai_model) : null

  # Environment variable => Container App secret alias.
  hsn_finder_secret_environment = var.enable_hsn_finder_secrets ? merge(
    local.hsn_ai_endpoint_direct == null ? { Ai__Endpoint = "hsn-ai-endpoint" } : {},
    { Ai__ApiKey = "hsn-ai-api-key" },
    local.hsn_ai_model_direct == null ? { Ai__Model = "hsn-ai-model" } : {},
    {
      ApiKey__Key                 = "hsn-service-api-key"
      GstLookup__IndiaCos__ApiKey = "gst-indiacos-key"
      GstLookup__GstinApi__ApiKey = "gst-gstinapi-key"
    },
  ) : {}

  # Container Apps secret aliases must fit in 20 characters.
  hsn_finder_vault_secret_names = {
    for alias in values(local.hsn_finder_secret_environment) : alias => lookup({
      gst-indiacos-key = "hsn-gst-indiacos-api-key"
      gst-gstinapi-key = "hsn-gst-gstinapi-api-key"
    }, alias, alias)
  }

  hsn_finder_environment = merge(
    {
      ASPNETCORE_ENVIRONMENT = "Production"
      ASPNETCORE_HTTP_PORTS  = "8080"
      GstLookup__Provider    = var.gst_lookup_provider
    },
    var.enable_hsn_finder_secrets && local.hsn_ai_endpoint_direct != null ? { Ai__Endpoint = local.hsn_ai_endpoint_direct } : {},
    var.enable_hsn_finder_secrets && local.hsn_ai_model_direct != null ? { Ai__Model = local.hsn_ai_model_direct } : {},
  )

  # The Merchant API identity already reads the whole Dev vault; base_url is non-secret and known to OpenTofu.
  merchant_hsn_service = var.enable_hsn_finder_secrets ? {
    base_url            = local.hsn_finder_origin
    api_key_secret_name = "hsn-service-api-key"
  } : null
}

resource "azurerm_user_assigned_identity" "hsn_finder" {
  name                = "id-hsn-finder-app-${local.env}"
  resource_group_name = data.azurerm_resource_group.main.name
  location            = var.location
}

# Read access to exactly its own secrets.
resource "azurerm_role_assignment" "hsn_finder_secret" {
  for_each = toset(values(local.hsn_finder_vault_secret_names))

  scope                = "${module.key_vault.id}/secrets/${each.key}"
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.hsn_finder.principal_id
}

resource "azurerm_container_app" "hsn_finder" {
  name                         = local.hsn_finder_name
  container_app_environment_id = module.environment_infrastructure.environment_id
  resource_group_name          = data.azurerm_resource_group.main.name
  revision_mode                = "Single"
  workload_profile_name        = "Consumption"

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.hsn_finder.id]
  }

  dynamic "secret" {
    for_each = local.hsn_finder_vault_secret_names

    content {
      name                = secret.key
      identity            = azurerm_user_assigned_identity.hsn_finder.id
      key_vault_secret_id = "${module.key_vault.vault_uri}secrets/${secret.value}"
    }
  }

  # Internal only: the Merchant API is its one caller.
  ingress {
    external_enabled           = false
    allow_insecure_connections = false
    target_port                = 8080
    transport                  = "auto"

    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  # One replica at most: the response cache and rate-limit counters are in-process.
  template {
    min_replicas = 1
    max_replicas = 1

    http_scale_rule {
      name                = "http-concurrency"
      concurrent_requests = "50"
    }

    container {
      name   = "hsn-finder"
      image  = lookup(local.deployed_app_images, local.hsn_finder_name, var.bootstrap_image)
      cpu    = 0.25
      memory = "0.5Gi"

      dynamic "env" {
        for_each = local.hsn_finder_environment

        content {
          name  = env.key
          value = env.value
        }
      }

      dynamic "env" {
        for_each = local.hsn_finder_secret_environment

        content {
          name        = env.key
          secret_name = env.value
        }
      }

      # The service has no health endpoint and answers 401 without a key, so the
      # probes check that the port accepts connections.
      startup_probe {
        transport               = "TCP"
        port                    = 8080
        failure_count_threshold = 30
        interval_seconds        = 10
        timeout                 = 5
      }

      liveness_probe {
        transport               = "TCP"
        port                    = 8080
        failure_count_threshold = 3
        interval_seconds        = 10
        timeout                 = 5
      }

      readiness_probe {
        transport               = "TCP"
        port                    = 8080
        failure_count_threshold = 3
        interval_seconds        = 10
        timeout                 = 5
      }
    }
  }

  depends_on = [azurerm_role_assignment.hsn_finder_secret]
}

resource "azurerm_role_assignment" "hsn_finder_deploy" {
  scope              = azurerm_container_app.hsn_finder.id
  role_definition_id = data.azurerm_role_definition.container_app_deployer.id
  principal_id       = data.azurerm_user_assigned_identity.deploy.principal_id
}

output "hsn_finder" {
  description = "HSN finder workload name, internal origin (the hsn-service-base-url value) and runtime identity"
  value = {
    name     = azurerm_container_app.hsn_finder.name
    origin   = local.hsn_finder_origin
    identity = azurerm_user_assigned_identity.hsn_finder.name
  }
}
