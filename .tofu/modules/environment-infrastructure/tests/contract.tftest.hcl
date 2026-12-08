mock_provider "azurerm" {
  mock_resource "azurerm_container_app_environment" {
    defaults = {
      id             = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/managedEnvironments/intelibill-env"
      default_domain = "mock.centralindia.azurecontainerapps.io"
    }
  }

  mock_resource "azurerm_container_app" {
    defaults = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-app"
    }
  }

  mock_resource "azurerm_container_app_job" {
    defaults = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/jobs/intelibill-migrate"
    }
  }
}

variables {
  env                       = "dev"
  resource_group_name       = "intelibill-shared"
  location                  = "centralindia"
  deploy_principal_id       = "10000000-0000-0000-0000-000000000001"
  deploy_role_definition_id = "/subscriptions/00000000-0000-0000-0000-000000000000/providers/Microsoft.Authorization/roleDefinitions/10000000-0000-0000-0000-000000000002"

  app_identity = {
    id           = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-app-dev"
    name         = "id-app-dev"
    client_id    = "7c33ca76-6977-4e45-9c42-fda8cd5b2aab"
    principal_id = "639aa307-3394-4da0-a5bf-bcecf7a36632"
  }

  migrator_identity = {
    id           = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-migrator-dev"
    name         = "id-migrator-dev"
    client_id    = "51dece82-a93c-466b-8a16-6eaca361db28"
    principal_id = "d4463264-a136-467a-af6d-e174d99dab26"
  }

  key_vault = {
    id                         = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.KeyVault/vaults/intelibill-dev-kv"
    vault_uri                  = "https://intelibill-dev-kv.vault.azure.net/"
    jwt_signing_key_id         = "https://intelibill-dev-kv.vault.azure.net/keys/jwt-signing"
    jwt_validation_public_keys = { "version1" = "merchant-public-pem" }
  }

  database = {
    host          = "intelibill-pg-01.postgres.database.azure.com"
    port          = 5432
    name          = "intelibill_dev"
    max_pool_size = 12
  }

  bootstrap_image = "ghcr.io/mendhak/http-https-echo@sha256:0fefe04350131d7bb28355e3bf037062643e45f4a8a32f23679529e1b09d8ce4"
}

run "dev_contract" {
  command = plan

  override_resource {
    target = azurerm_container_app_environment.main
    values = {
      id             = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/managedEnvironments/intelibill-dev-env"
      default_domain = "mock.centralindia.azurecontainerapps.io"
    }
  }

  override_resource {
    target = azurerm_container_app.api
    values = {
      id                    = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-dev-api"
      outbound_ip_addresses = ["20.10.0.1"]
    }
  }

  override_resource {
    target = azurerm_container_app.web
    values = {
      id                    = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-dev-web"
      outbound_ip_addresses = ["20.10.0.2"]
    }
  }

  override_resource {
    target = azurerm_container_app_job.migrate
    values = {
      id                    = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/jobs/intelibill-dev-migrate"
      outbound_ip_addresses = ["20.10.0.3"]
    }
  }

  assert {
    condition = (
      azurerm_container_app_environment.main.name == "intelibill-dev-env" &&
      length(azurerm_container_app_environment.main.workload_profile) == 1 &&
      one(azurerm_container_app_environment.main.workload_profile).name == "Consumption" &&
      one(azurerm_container_app_environment.main.workload_profile).workload_profile_type == "Consumption"
    )
    error_message = "The dev Container Apps environment contract changed."
  }

  assert {
    condition = !can(regex(
      "(?m)^\\s*(logs_destination|log_analytics_workspace_id)\\s*=",
      file("${path.root}/main.tf"),
    ))
    error_message = "Dev Container Apps must stream logs without configuring a storage destination."
  }

  assert {
    condition = (
      azurerm_container_app.api.name == "intelibill-dev-api" &&
      azurerm_container_app.web.name == "intelibill-dev-web" &&
      azurerm_container_app_job.migrate.name == "intelibill-dev-migrate"
    )
    error_message = "Environment workload names must be stable."
  }

  assert {
    condition = (
      azurerm_container_app.api.revision_mode == "Single" &&
      !azurerm_container_app.api.ingress[0].external_enabled &&
      !azurerm_container_app.api.ingress[0].allow_insecure_connections &&
      azurerm_container_app.api.ingress[0].target_port == 8080 &&
      azurerm_container_app.api.ingress[0].transport == "auto" &&
      azurerm_container_app.web.revision_mode == "Single" &&
      azurerm_container_app.web.ingress[0].external_enabled &&
      !azurerm_container_app.web.ingress[0].allow_insecure_connections &&
      azurerm_container_app.web.ingress[0].target_port == 4000 &&
      azurerm_container_app.web.ingress[0].transport == "auto"
    )
    error_message = "Ingress must keep the API internal, the web external, and both HTTPS-only."
  }

  assert {
    condition = (
      length(azurerm_container_app.api.identity) == 1 &&
      azurerm_container_app.api.identity[0].type == "UserAssigned" &&
      azurerm_container_app.api.identity[0].identity_ids == toset([var.app_identity.id]) &&
      length(azurerm_container_app.web.identity) == 0 &&
      length(azurerm_container_app_job.migrate.identity) == 1 &&
      azurerm_container_app_job.migrate.identity[0].type == "UserAssigned" &&
      azurerm_container_app_job.migrate.identity[0].identity_ids == toset([var.migrator_identity.id])
    )
    error_message = "Workloads must reuse only their supplied identities and the web must stay identity-free."
  }

  assert {
    condition = (
      azurerm_container_app.api.workload_profile_name == "Consumption" &&
      azurerm_container_app.api.template[0].container[0].cpu == 0.75 &&
      azurerm_container_app.api.template[0].container[0].memory == "1.5Gi" &&
      azurerm_container_app.web.workload_profile_name == "Consumption" &&
      azurerm_container_app.web.template[0].container[0].cpu == 0.25 &&
      azurerm_container_app.web.template[0].container[0].memory == "0.5Gi"
    )
    error_message = "Dev API must use 0.75 vCPU / 1.5 GiB while the web remains at the consumption floor."
  }

  assert {
    condition = (
      azurerm_container_app.api.template[0].min_replicas == 1 &&
      azurerm_container_app.api.template[0].max_replicas == 1 &&
      azurerm_container_app.api.template[0].cooldown_period_in_seconds == null &&
      azurerm_container_app.api.template[0].http_scale_rule[0].name == "http-concurrency" &&
      azurerm_container_app.api.template[0].http_scale_rule[0].concurrent_requests == "50" &&
      azurerm_container_app.web.template[0].min_replicas == 1 &&
      azurerm_container_app.web.template[0].max_replicas == 1 &&
      azurerm_container_app.web.template[0].cooldown_period_in_seconds == null &&
      azurerm_container_app.web.template[0].http_scale_rule[0].name == "http-concurrency" &&
      azurerm_container_app.web.template[0].http_scale_rule[0].concurrent_requests == "50"
    )
    error_message = "Both dev apps must keep exactly one replica and never scale to zero."
  }

  assert {
    condition = (
      azurerm_container_app.api.template[0].container[0].startup_probe[0].path == "/health/live" &&
      azurerm_container_app.api.template[0].container[0].startup_probe[0].port == 8080 &&
      azurerm_container_app.api.template[0].container[0].startup_probe[0].failure_count_threshold == 30 &&
      azurerm_container_app.api.template[0].container[0].startup_probe[0].interval_seconds == 10 &&
      azurerm_container_app.api.template[0].container[0].startup_probe[0].timeout == 5 &&
      azurerm_container_app.api.template[0].container[0].liveness_probe[0].path == "/health/live" &&
      azurerm_container_app.api.template[0].container[0].liveness_probe[0].port == 8080 &&
      azurerm_container_app.api.template[0].container[0].liveness_probe[0].failure_count_threshold == 3 &&
      azurerm_container_app.api.template[0].container[0].liveness_probe[0].interval_seconds == 10 &&
      azurerm_container_app.api.template[0].container[0].liveness_probe[0].timeout == 5 &&
      azurerm_container_app.api.template[0].container[0].readiness_probe[0].path == "/health/ready" &&
      azurerm_container_app.api.template[0].container[0].readiness_probe[0].port == 8080 &&
      azurerm_container_app.api.template[0].container[0].readiness_probe[0].failure_count_threshold == 3 &&
      azurerm_container_app.api.template[0].container[0].readiness_probe[0].interval_seconds == 10 &&
      azurerm_container_app.api.template[0].container[0].readiness_probe[0].timeout == 5
    )
    error_message = "API probes must distinguish liveness from database-backed readiness."
  }

  assert {
    condition = alltrue([
      for probe in [
        azurerm_container_app.web.template[0].container[0].startup_probe[0],
        azurerm_container_app.web.template[0].container[0].liveness_probe[0],
        azurerm_container_app.web.template[0].container[0].readiness_probe[0],
      ] :
      probe.path == "/" && probe.port == 4000 && probe.interval_seconds == 10 && probe.timeout == 5
      ]) && (
      azurerm_container_app.web.template[0].container[0].startup_probe[0].failure_count_threshold == 30 &&
      azurerm_container_app.web.template[0].container[0].liveness_probe[0].failure_count_threshold == 3 &&
      azurerm_container_app.web.template[0].container[0].readiness_probe[0].failure_count_threshold == 3
    )
    error_message = "Web probes must use the app shell with the approved timings."
  }

  assert {
    condition = (
      azurerm_container_app_job.migrate.workload_profile_name == "Consumption" &&
      azurerm_container_app_job.migrate.replica_retry_limit == 0 &&
      azurerm_container_app_job.migrate.replica_timeout_in_seconds == 1800 &&
      length(azurerm_container_app_job.migrate.manual_trigger_config) == 1 &&
      azurerm_container_app_job.migrate.manual_trigger_config[0].parallelism == 1 &&
      azurerm_container_app_job.migrate.manual_trigger_config[0].replica_completion_count == 1 &&
      azurerm_container_app_job.migrate.template[0].container[0].cpu == 0.5 &&
      azurerm_container_app_job.migrate.template[0].container[0].memory == "1Gi"
    )
    error_message = "Migration must remain a bounded, manual, single-replica job."
  }

  assert {
    condition = {
      for setting in azurerm_container_app.api.template[0].container[0].env :
      setting.name => coalesce(setting.value, setting.secret_name)
      } == {
      ASPNETCORE_ENVIRONMENT                = "Production"
      ASPNETCORE_HTTP_PORTS                 = "8080"
      Email__Enabled                        = "false"
      Email__LocalCapture                   = "false"
      HTTP_PORT                             = "8080"
      AZURE_CLIENT_ID                       = var.app_identity.client_id
      Database__Host                        = var.database.host
      Database__Port                        = tostring(var.database.port)
      Database__Database                    = var.database.name
      Database__Username                    = var.app_identity.name
      Database__UseEntraAuth                = "true"
      Database__MaxPoolSize                 = tostring(var.database.max_pool_size)
      Jwt__SigningMode                      = "KeyVault"
      Jwt__KeyVaultKeyId                    = var.key_vault.jwt_signing_key_id
      Jwt__ValidationPublicKeys__version1   = "merchant-public-pem"
      Jwt__Issuer                           = "Intelibill-dev"
      Jwt__Audience                         = "Intelibill-dev"
      App__BaseUrl                          = "https://${azurerm_container_app.web.ingress[0].fqdn}"
      Proxy__Enabled                        = "true"
      Proxy__ForwardLimit                   = "2"
      Proxy__TrustAnyProxy                  = "true"
      Observability__NewRelic__OtlpEndpoint = "https://otlp.nr-data.net:4318"
      Observability__NewRelic__ServiceName  = "Intelibill.Api"
      Observability__NewRelic__Environment  = "dev"
    }
    error_message = "The API environment must exactly match the approved secret-free runtime contract."
  }

  assert {
    condition = {
      for setting in azurerm_container_app.web.template[0].container[0].env :
      setting.name => coalesce(setting.value, setting.secret_name)
      } == {
      HTTP_PORT  = "4000"
      PORT       = "4000"
      API_ORIGIN = "https://intelibill-dev-api.internal.${azurerm_container_app_environment.main.default_domain}"
      NODE_ENV   = "production"
    }
    error_message = "The web environment must exactly implement the same-origin proxy contract."
  }

  assert {
    condition = {
      for setting in azurerm_container_app_job.migrate.template[0].container[0].env :
      setting.name => coalesce(setting.value, setting.secret_name)
      } == {
      HTTP_PORT              = "8080"
      AZURE_CLIENT_ID        = var.migrator_identity.client_id
      Database__Host         = var.database.host
      Database__Port         = tostring(var.database.port)
      Database__Database     = var.database.name
      Database__Username     = var.migrator_identity.name
      Database__UseEntraAuth = "true"
      Database__MaxPoolSize  = tostring(var.database.max_pool_size)
    }
    error_message = "The migration environment must contain only its HTTP and Entra database settings."
  }

  assert {
    condition = (
      length(azurerm_container_app.api.secret) == 0 &&
      !output.observability_secret_configured &&
      alltrue([
        for name in keys({
          for setting in azurerm_container_app.api.template[0].container[0].env :
          setting.name => coalesce(setting.value, setting.secret_name)
        }) :
        name != "Database__Password" &&
        name != "Jwt__Secret" &&
        !startswith(name, "Cors__AllowedOrigins")
      ])
    )
    error_message = "Secret values and CORS origins must be absent, with New Relic disabled by default."
  }

  assert {
    condition = (
      length(azurerm_role_assignment.deploy) == 3 &&
      toset([for assignment in azurerm_role_assignment.deploy : assignment.scope]) == toset([
        azurerm_container_app.api.id,
        azurerm_container_app.web.id,
        azurerm_container_app_job.migrate.id,
      ]) &&
      alltrue([
        for assignment in azurerm_role_assignment.deploy :
        assignment.principal_id == var.deploy_principal_id &&
        assignment.role_definition_id == var.deploy_role_definition_id
      ])
    )
    error_message = "Deploy access must consist of exactly three workload-scoped assignments."
  }

  assert {
    condition = output.outbound_ip_addresses == toset([
      "20.10.0.1",
      "20.10.0.2",
      "20.10.0.3",
    ])
    error_message = "The outbound address output must union every advertised app and job address."
  }
}

run "prod_sizing_contract" {
  command = plan

  variables {
    env = "prod"
  }

  override_resource {
    target = azurerm_container_app_environment.main
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/managedEnvironments/intelibill-prod-env"
    }
  }

  override_resource {
    target = azurerm_container_app.api
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-prod-api"
    }
  }

  override_resource {
    target = azurerm_container_app.web
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-prod-web"
    }
  }

  override_resource {
    target = azurerm_container_app_job.migrate
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/jobs/intelibill-prod-migrate"
    }
  }

  assert {
    condition = (
      azurerm_container_app_environment.main.name == "intelibill-prod-env" &&
      azurerm_container_app.api.name == "intelibill-prod-api" &&
      azurerm_container_app.web.name == "intelibill-prod-web" &&
      azurerm_container_app_job.migrate.name == "intelibill-prod-migrate" &&
      azurerm_container_app.api.template[0].container[0].cpu == 0.75 &&
      azurerm_container_app.api.template[0].container[0].memory == "1.5Gi" &&
      azurerm_container_app.web.template[0].container[0].cpu == 0.5 &&
      azurerm_container_app.web.template[0].container[0].memory == "1Gi" &&
      azurerm_container_app.api.template[0].min_replicas == 1 &&
      azurerm_container_app.api.template[0].max_replicas == 1 &&
      azurerm_container_app.api.template[0].cooldown_period_in_seconds == null &&
      azurerm_container_app.web.template[0].min_replicas == 1 &&
      azurerm_container_app.web.template[0].max_replicas == 1 &&
      azurerm_container_app.web.template[0].cooldown_period_in_seconds == null
    )
    error_message = "Prod must use its names and approved sizing with exactly one replica and the default cooldown."
  }
}

# LicensingStack: the local Compose stack's fixture settings (Development environment,
# Mailpit capture, relaxed rate limits, literal JWT/outbox keys, fixed local
# database logins, licensing database settings) must never reach production.
run "prod_excludes_local_stack_settings" {
  command = plan

  variables {
    env = "prod"
    # The shared fixture names its database intelibill_dev, the local stack's
    # merchant database; production names its own.
    database = {
      host          = "intelibill-pg-01.postgres.database.azure.com"
      port          = 5432
      name          = "intelibill_prod"
      max_pool_size = 12
    }
  }

  assert {
    condition = alltrue([
      for container in concat(
        azurerm_container_app.api.template[0].container,
        azurerm_container_app.web.template[0].container,
        azurerm_container_app_job.migrate.template[0].container,
        ) : alltrue([
          for setting in container.env : !(
            setting.name == "ASPNETCORE_ENVIRONMENT" && setting.value != "Production" ||
            setting.name == "Email__LocalCapture" && setting.value != "false" ||
            setting.name == "Email__Host" && setting.value == "mailpit" ||
            setting.name == "RateLimiting__RelaxEndpointPolicies" ||
            setting.name == "DistributedCache__CreateIfNotExists" && setting.value == "true" ||
            setting.name == "Audit__ConnectionString" ||
            setting.name == "Audit__CreateIfNotExists" && setting.value == "true" ||
            setting.name == "Audit__Provider" && setting.value == "Disabled" ||
            setting.name == "Jwt__Secret" ||
            setting.name == "Identity__OutboxKey" && setting.value != null ||
            setting.name == "Database__Password" ||
            setting.name == "Database__UseEntraAuth" && setting.value != "true" ||
            startswith(setting.name, "LicensingDatabase__") ||
            startswith(setting.name, "LicensingMigrationDatabase__") ||
            contains([
              "intelibill",
              "intelibill_app",
              "intelibill_licensing_migrator",
              "intelibill_licensing_app",
              "intelibill_dev",
              "intelibill_licensing_dev",
              "postgres",
              "http://backend:8080",
              "http://licensing-api:8080",
              "http://localhost:4000",
            ], coalesce(setting.value, "<secret reference>"))
          )
      ])
    ])
    error_message = "Production workloads must not carry local Compose stack, fixture or licensing development settings."
  }

  assert {
    condition = alltrue([
      for setting in azurerm_container_app.api.template[0].container[0].env :
      setting.value == "Production" if setting.name == "ASPNETCORE_ENVIRONMENT"
      ]) && length([
      for setting in azurerm_container_app.api.template[0].container[0].env : setting
      if setting.name == "ASPNETCORE_ENVIRONMENT"
    ]) == 1
    error_message = "The production API must state the Production environment exactly once."
  }
}

run "optional_secret_contract" {
  command = plan

  variables {
    new_relic_api_key_secret_name = "new-relic-api-key"
    new_relic_otlp_endpoint       = "https://otlp.eu01.nr-data.net:4318"
  }

  override_resource {
    target = azurerm_container_app_environment.main
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/managedEnvironments/intelibill-dev-env"
    }
  }

  override_resource {
    target = azurerm_container_app.api
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-dev-api"
    }
  }

  override_resource {
    target = azurerm_container_app.web
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/containerApps/intelibill-dev-web"
    }
  }

  override_resource {
    target = azurerm_container_app_job.migrate
    values = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/intelibill-shared/providers/Microsoft.App/jobs/intelibill-dev-migrate"
    }
  }

  assert {
    condition = (
      output.observability_secret_configured &&
      length(azurerm_container_app.api.secret) == 1 &&
      one(azurerm_container_app.api.secret).name == "new-relic-api-key" &&
      one(azurerm_container_app.api.secret).identity == var.app_identity.id &&
      one(azurerm_container_app.api.secret).key_vault_secret_id == "https://intelibill-dev-kv.vault.azure.net/secrets/new-relic-api-key" &&
      {
        for setting in azurerm_container_app.api.template[0].container[0].env :
        setting.name => coalesce(setting.value, setting.secret_name)
      }["Observability__NewRelic__ApiKey"] == "new-relic-api-key" &&
      {
        for setting in azurerm_container_app.api.template[0].container[0].env :
        setting.name => coalesce(setting.value, setting.secret_name)
      }["Observability__NewRelic__OtlpEndpoint"] == "https://otlp.eu01.nr-data.net:4318"
    )
    error_message = "The optional New Relic key must use a versionless Key Vault reference."
  }
}

run "reject_empty_secret_name" {
  command = plan

  variables {
    new_relic_api_key_secret_name = ""
  }

  expect_failures = [var.new_relic_api_key_secret_name]
}

run "reject_path_secret_name" {
  command = plan

  variables {
    new_relic_api_key_secret_name = "integrations/new-relic-api-key"
  }

  expect_failures = [var.new_relic_api_key_secret_name]
}

run "reject_versioned_secret_name" {
  command = plan

  variables {
    new_relic_api_key_secret_name = "new-relic-api-key/0123456789abcdef0123456789abcdef"
  }

  expect_failures = [var.new_relic_api_key_secret_name]
}

run "reject_invalid_secret_name_character" {
  command = plan

  variables {
    new_relic_api_key_secret_name = "new_relic_api_key"
  }

  expect_failures = [var.new_relic_api_key_secret_name]
}

run "reject_tagged_image" {
  command = plan

  variables {
    bootstrap_image = "ghcr.io/mendhak/http-https-echo:31"
  }

  expect_failures = [var.bootstrap_image]
}

run "reject_uppercase_digest" {
  command = plan

  variables {
    bootstrap_image = "ghcr.io/mendhak/http-https-echo@sha256:0FEFE04350131D7BB28355E3BF037062643E45F4A8A32F23679529E1B09D8CE4"
  }

  expect_failures = [var.bootstrap_image]
}

run "reject_short_digest" {
  command = plan

  variables {
    bootstrap_image = "ghcr.io/mendhak/http-https-echo@sha256:0fefe043"
  }

  expect_failures = [var.bootstrap_image]
}

# These assertions catch missing mail wiring, leaked literal credentials,
# incorrect managed identity/URI, and accidental deployment capture mode.
run "mail_delivery_key_vault_contract" {
  command = plan

  variables {
    new_relic_api_key_secret_name = "new-relic-api-key"
    mail_delivery = {
      enabled                = true
      host_secret_name       = "smtp-host"
      port                   = 587
      username_secret_name   = "smtp-user"
      from_email_secret_name = "smtp-from"
      from_name              = "Intelibill security"
      password_secret_name   = "smtp-pass"
      outbox_key_secret_name = "identity-mail-aes-key"
    }
  }

  assert {
    condition = {
      for setting in azurerm_container_app.api.template[0].container[0].env :
      setting.name => setting.value if startswith(setting.name, "Email__") && setting.secret_name == null
      } == {
      Email__Enabled      = "true"
      Email__LocalCapture = "false"
      Email__Port         = "587"
      Email__UseStartTls  = "true"
      Email__FromName     = "Intelibill security"
    }
    error_message = "Enabled deployment mail must receive SMTP sender settings with local capture disabled."
  }

  assert {
    condition = {
      for setting in azurerm_container_app.api.template[0].container[0].env :
      setting.name => { secret_name = setting.secret_name, literal_absent = setting.value == null }
      if contains(["Email__Host", "Email__Username", "Email__Password", "Email__FromEmail", "Identity__OutboxKey"], setting.name)
      } == {
      Email__Host         = { secret_name = "dotplus-smtp-host", literal_absent = true }
      Email__Username     = { secret_name = "dotplus-smtp-user", literal_absent = true }
      Email__Password     = { secret_name = "dotplus-smtp-pass", literal_absent = true }
      Email__FromEmail    = { secret_name = "dotplus-smtp-from", literal_absent = true }
      Identity__OutboxKey = { secret_name = "identity-outbox-key", literal_absent = true }
    }
    error_message = "SMTP credentials, sender, host and outbox key must be secret references without literal environment values."
  }

  assert {
    condition = length(azurerm_container_app.api.secret) == 6 && {
      for secret in azurerm_container_app.api.secret :
      secret.name => secret.key_vault_secret_id if secret.name != "new-relic-api-key"
      } == {
      dotplus-smtp-host   = "https://intelibill-dev-kv.vault.azure.net/secrets/smtp-host"
      dotplus-smtp-user   = "https://intelibill-dev-kv.vault.azure.net/secrets/smtp-user"
      dotplus-smtp-pass   = "https://intelibill-dev-kv.vault.azure.net/secrets/smtp-pass"
      dotplus-smtp-from   = "https://intelibill-dev-kv.vault.azure.net/secrets/smtp-from"
      identity-outbox-key = "https://intelibill-dev-kv.vault.azure.net/secrets/identity-mail-aes-key"
      } && alltrue([
        for secret in azurerm_container_app.api.secret :
        secret.identity == var.app_identity.id && secret.value == null
    ])
    error_message = "All mail references must use versionless vault URIs and the app identity, without storing secret values."
  }
}

run "disabled_mail_retains_outbox_key_reference" {
  command = plan
  variables {
    mail_delivery = { outbox_key_secret_name = "identity-mail-aes-key" }
  }
  assert {
    condition = {
      for setting in azurerm_container_app.api.template[0].container[0].env : setting.name => coalesce(setting.value, setting.secret_name)
      if startswith(setting.name, "Email__") || setting.name == "Identity__OutboxKey"
      } == {
      Email__Enabled      = "false"
      Email__LocalCapture = "false"
      Identity__OutboxKey = "identity-outbox-key"
    }
    error_message = "Pausing delivery must retain an explicitly supplied persistent outbox key reference."
  }
}

run "reject_mail_missing_password_reference" {
  command = plan
  variables {
    mail_delivery = { enabled = true, host_secret_name = "smtp-host", username_secret_name = "smtp-user", from_email_secret_name = "smtp-from", outbox_key_secret_name = "identity-mail-aes-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_missing_outbox_reference" {
  command = plan
  variables {
    mail_delivery = { enabled = true, host_secret_name = "smtp-host", username_secret_name = "smtp-user", from_email_secret_name = "smtp-from", password_secret_name = "smtp-pass" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_missing_smtp_host" {
  command = plan
  variables {
    mail_delivery = { enabled = true, username_secret_name = "smtp-user", from_email_secret_name = "smtp-from", password_secret_name = "smtp-pass", outbox_key_secret_name = "identity-mail-aes-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_missing_smtp_username" {
  command = plan
  variables {
    mail_delivery = { enabled = true, host_secret_name = "smtp-host", from_email_secret_name = "smtp-from", password_secret_name = "smtp-pass", outbox_key_secret_name = "identity-mail-aes-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_missing_sender" {
  command = plan
  variables {
    mail_delivery = { enabled = true, host_secret_name = "smtp-host", username_secret_name = "smtp-user", password_secret_name = "smtp-pass", outbox_key_secret_name = "identity-mail-aes-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_empty_sender_name" {
  command = plan
  variables {
    mail_delivery = { enabled = true, host_secret_name = "smtp-host", username_secret_name = "smtp-user", from_email_secret_name = "smtp-from", from_name = " ", password_secret_name = "smtp-pass", outbox_key_secret_name = "identity-mail-aes-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_disabled_starttls" {
  command = plan
  variables {
    mail_delivery = { enabled = true, use_start_tls = false, host_secret_name = "smtp-host", username_secret_name = "smtp-user", from_email_secret_name = "smtp-from", password_secret_name = "smtp-pass", outbox_key_secret_name = "identity-mail-aes-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_port_zero" {
  command = plan
  variables {
    mail_delivery = { port = 0 }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_port_high" {
  command = plan
  variables {
    mail_delivery = { port = 65536 }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_port_fractional" {
  command = plan
  variables {
    mail_delivery = { port = 587.5 }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_password_secret_name_empty" {
  command = plan
  variables {
    mail_delivery = { password_secret_name = "" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_password_secret_name_path" {
  command = plan
  variables {
    mail_delivery = { password_secret_name = "secrets/mail-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_password_secret_name_versioned" {
  command = plan
  variables {
    mail_delivery = { password_secret_name = "mail-key/123" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_password_secret_name_underscore" {
  command = plan
  variables {
    mail_delivery = { password_secret_name = "mail_key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_password_secret_name_too_long" {
  command = plan
  variables {
    mail_delivery = { password_secret_name = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_outbox_key_secret_name_empty" {
  command = plan
  variables {
    mail_delivery = { outbox_key_secret_name = "" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_outbox_key_secret_name_path" {
  command = plan
  variables {
    mail_delivery = { outbox_key_secret_name = "secrets/mail-key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_outbox_key_secret_name_versioned" {
  command = plan
  variables {
    mail_delivery = { outbox_key_secret_name = "mail-key/123" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_outbox_key_secret_name_underscore" {
  command = plan
  variables {
    mail_delivery = { outbox_key_secret_name = "mail_key" }
  }
  expect_failures = [var.mail_delivery]
}

run "reject_mail_outbox_key_secret_name_too_long" {
  command = plan
  variables {
    mail_delivery = { outbox_key_secret_name = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" }
  }
  expect_failures = [var.mail_delivery]
}

run "file_storage_wires_managed_identity_blob_settings_to_api_only" {
  command = plan

  variables {
    file_storage = {
      service_uri    = "https://intelibilldevfiles.blob.core.windows.net"
      container_name = "tenant-files"
    }
  }

  assert {
    condition = {
      for setting in azurerm_container_app.api.template[0].container[0].env :
      setting.name => setting.value
      if startswith(setting.name, "FileStorage__") && setting.secret_name == null
      } == {
      FileStorage__Provider                = "AzureBlob"
      FileStorage__BlobServiceUri          = "https://intelibilldevfiles.blob.core.windows.net"
      FileStorage__ContainerName           = "tenant-files"
      FileStorage__ManagedIdentityClientId = var.app_identity.client_id
    }
    error_message = "The API must receive all four FileStorage__* plain settings using the app managed identity client ID."
  }

  assert {
    condition = {
      for setting in output.resolved_contract.api.env :
      setting.name => setting.value
      if startswith(setting.name, "FileStorage__") && setting.secret_name == null
      } == {
      FileStorage__Provider                = "AzureBlob"
      FileStorage__BlobServiceUri          = "https://intelibilldevfiles.blob.core.windows.net"
      FileStorage__ContainerName           = "tenant-files"
      FileStorage__ManagedIdentityClientId = var.app_identity.client_id
    }
    error_message = "resolved_contract.api.env must expose the FileStorage__* settings."
  }

  assert {
    condition = (
      length(azurerm_container_app.api.secret) == 0 &&
      alltrue([
        for setting in concat(
          azurerm_container_app.web.template[0].container[0].env,
          azurerm_container_app_job.migrate.template[0].container[0].env,
        ) : !startswith(setting.name, "FileStorage__")
      ])
    )
    error_message = "Blob storage must use managed identity with no API secrets and must not be exposed to web or migrate."
  }
}

run "reject_file_storage_non_https_uri" {
  command = plan
  variables {
    file_storage = {
      service_uri    = "http://intelibilldevfiles.blob.core.windows.net"
      container_name = "tenant-files"
    }
  }
  expect_failures = [var.file_storage]
}

run "reject_file_storage_uri_with_path" {
  command = plan
  variables {
    file_storage = {
      service_uri    = "https://intelibilldevfiles.blob.core.windows.net/tenant-files"
      container_name = "tenant-files"
    }
  }
  expect_failures = [var.file_storage]
}

run "reject_file_storage_invalid_container_name" {
  command = plan
  variables {
    file_storage = {
      service_uri    = "https://intelibilldevfiles.blob.core.windows.net"
      container_name = "Tenant--Files"
    }
  }
  expect_failures = [var.file_storage]
}

run "audit_storage_wires_managed_identity_settings_to_api_only" {
  command = plan

  variables {
    audit_storage = {
      blob_service_uri      = "https://intelibilldevaudit.blob.core.windows.net"
      table_service_uri     = "https://intelibilldevaudit.table.core.windows.net"
      container_name        = "audit"
      table_name_prefix     = "audit"
      ship_interval_minutes = 15
    }
  }

  assert {
    condition = {
      for setting in azurerm_container_app.api.template[0].container[0].env :
      setting.name => setting.value
      if startswith(setting.name, "Audit__") && setting.secret_name == null
      } == {
      Audit__Provider                = "Azure"
      Audit__BlobServiceUri          = "https://intelibilldevaudit.blob.core.windows.net"
      Audit__TableServiceUri         = "https://intelibilldevaudit.table.core.windows.net"
      Audit__ContainerName           = "audit"
      Audit__TableNamePrefix         = "audit"
      Audit__ShipIntervalMinutes     = "15"
      Audit__ManagedIdentityClientId = var.app_identity.client_id
    }
    error_message = "The API must receive all Audit__* plain settings using the app managed identity client ID."
  }

  assert {
    condition = {
      for setting in output.resolved_contract.api.env :
      setting.name => setting.value
      if startswith(setting.name, "Audit__") && setting.secret_name == null
      } == {
      Audit__Provider                = "Azure"
      Audit__BlobServiceUri          = "https://intelibilldevaudit.blob.core.windows.net"
      Audit__TableServiceUri         = "https://intelibilldevaudit.table.core.windows.net"
      Audit__ContainerName           = "audit"
      Audit__TableNamePrefix         = "audit"
      Audit__ShipIntervalMinutes     = "15"
      Audit__ManagedIdentityClientId = var.app_identity.client_id
    }
    error_message = "resolved_contract.api.env must expose the Audit__* settings."
  }

  assert {
    condition = (
      length(azurerm_container_app.api.secret) == 0 &&
      alltrue([
        for setting in concat(
          azurerm_container_app.web.template[0].container[0].env,
          azurerm_container_app_job.migrate.template[0].container[0].env,
        ) : !startswith(setting.name, "Audit__")
      ])
    )
    error_message = "Audit storage must use managed identity with no API secrets and must not be exposed to web or migrate."
  }
}

run "reject_audit_storage_non_https_blob_uri" {
  command = plan
  variables {
    audit_storage = {
      blob_service_uri  = "http://intelibilldevaudit.blob.core.windows.net"
      table_service_uri = "https://intelibilldevaudit.table.core.windows.net"
    }
  }
  expect_failures = [var.audit_storage]
}

run "reject_audit_storage_non_https_table_uri" {
  command = plan
  variables {
    audit_storage = {
      blob_service_uri  = "https://intelibilldevaudit.blob.core.windows.net"
      table_service_uri = "https://intelibilldevaudit.table.core.windows.net/audit"
    }
  }
  expect_failures = [var.audit_storage]
}

run "reject_audit_storage_invalid_table_prefix" {
  command = plan
  variables {
    audit_storage = {
      blob_service_uri  = "https://intelibilldevaudit.blob.core.windows.net"
      table_service_uri = "https://intelibilldevaudit.table.core.windows.net"
      table_name_prefix = "1audit-bad"
    }
  }
  expect_failures = [var.audit_storage]
}

run "reject_audit_storage_invalid_ship_interval" {
  command = plan
  variables {
    audit_storage = {
      blob_service_uri      = "https://intelibilldevaudit.blob.core.windows.net"
      table_service_uri     = "https://intelibilldevaudit.table.core.windows.net"
      ship_interval_minutes = 61
    }
  }
  expect_failures = [var.audit_storage]
}
