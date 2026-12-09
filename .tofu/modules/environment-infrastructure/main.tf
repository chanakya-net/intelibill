terraform {
  required_version = ">= 1.8"

  required_providers {
    azurerm = { source = "hashicorp/azurerm", version = "~> 4.0" }
  }
}

locals {
  api_resources = {
    dev  = { cpu = 0.75, memory = "1.5Gi" }
    prod = { cpu = 0.75, memory = "1.5Gi" }
  }

  web_resources = {
    dev  = { cpu = 0.25, memory = "0.5Gi" }
    prod = { cpu = 0.5, memory = "1Gi" }
  }

  mail_secret_references = {
    for alias, name in merge(var.mail_delivery.enabled ? {
      dotplus-smtp-host = var.mail_delivery.host_secret_name
      dotplus-smtp-user = var.mail_delivery.username_secret_name
      dotplus-smtp-pass = var.mail_delivery.password_secret_name
      dotplus-smtp-from = var.mail_delivery.from_email_secret_name
      } : {}, {
      identity-outbox-key = var.mail_delivery.outbox_key_secret_name
    }) : alias => name if name != null
  }

  mail_secret_environment = {
    for name, alias in {
      Email__Host         = "dotplus-smtp-host"
      Email__Username     = "dotplus-smtp-user"
      Email__Password     = "dotplus-smtp-pass"
      Email__FromEmail    = "dotplus-smtp-from"
      Identity__OutboxKey = "identity-outbox-key"
    } : name => alias if contains(keys(local.mail_secret_references), alias)
  }

  # Container App secret alias => Key Vault secret name, and environment variable => alias.
  hsn_secret_references = var.hsn_service == null ? {} : merge(
    var.hsn_service.base_url_secret_name != null ? { hsn-service-base-url = var.hsn_service.base_url_secret_name } : {},
    { hsn-service-api-key = var.hsn_service.api_key_secret_name },
  )

  hsn_secret_environment = var.hsn_service == null ? {} : merge(
    var.hsn_service.base_url_secret_name != null ? { HsnService__BaseUrl = "hsn-service-base-url" } : {},
    { HsnService__ApiKey = "hsn-service-api-key" },
  )

  hsn_plain_environment = var.hsn_service != null && var.hsn_service.base_url != null ? {
    HsnService__BaseUrl = var.hsn_service.base_url
  } : {}

  file_storage_environment = var.file_storage == null ? {} : {
    FileStorage__Provider                = "AzureBlob"
    FileStorage__BlobServiceUri          = var.file_storage.service_uri
    FileStorage__ContainerName           = var.file_storage.container_name
    FileStorage__ManagedIdentityClientId = var.app_identity.client_id
  }

  audit_environment = var.audit_storage == null ? {} : {
    Audit__Provider                = "Azure"
    Audit__BlobServiceUri          = var.audit_storage.blob_service_uri
    Audit__TableServiceUri         = var.audit_storage.table_service_uri
    Audit__ContainerName           = var.audit_storage.container_name
    Audit__TableNamePrefix         = var.audit_storage.table_name_prefix
    Audit__ShipIntervalMinutes     = tostring(var.audit_storage.ship_interval_minutes)
    Audit__ManagedIdentityClientId = var.app_identity.client_id
  }

  api_environment = merge({
    ASPNETCORE_ENVIRONMENT                = "Production"
    Email__Enabled                        = tostring(var.mail_delivery.enabled)
    Email__LocalCapture                   = "false"
    ASPNETCORE_HTTP_PORTS                 = "8080"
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
    Jwt__Issuer                           = "Intelibill-${var.env}"
    Jwt__Audience                         = "Intelibill-${var.env}"
    App__BaseUrl                          = "https://${azurerm_container_app.web.ingress[0].fqdn}"
    Proxy__Enabled                        = "true"
    Proxy__ForwardLimit                   = "2"
    Proxy__TrustAnyProxy                  = "true"
    Observability__NewRelic__OtlpEndpoint = var.new_relic_otlp_endpoint
    Observability__NewRelic__ServiceName  = var.new_relic_service_name
    Observability__NewRelic__Environment  = var.env
    }, var.api_log_minimum_level == null ? {} : {
    Observability__Logging__MinimumLevel = var.api_log_minimum_level
    }, var.mail_delivery.enabled ? {
    Email__Port        = tostring(var.mail_delivery.port)
    Email__UseStartTls = tostring(var.mail_delivery.use_start_tls)
    Email__FromName    = var.mail_delivery.from_name
    } : {}, {
    for version, pem in var.key_vault.jwt_validation_public_keys : "Jwt__ValidationPublicKeys__${version}" => pem
  }, local.hsn_plain_environment, local.file_storage_environment, local.audit_environment, var.peer_environment)

  web_environment = {
    HTTP_PORT  = "4000"
    PORT       = "4000"
    API_ORIGIN = "https://intelibill-${var.env}-api.internal.${azurerm_container_app_environment.main.default_domain}"
    NODE_ENV   = "production"
  }

  migration_environment = {
    HTTP_PORT              = "8080"
    AZURE_CLIENT_ID        = var.migrator_identity.client_id
    Database__Host         = var.database.host
    Database__Port         = tostring(var.database.port)
    Database__Database     = var.database.name
    Database__Username     = var.migrator_identity.name
    Database__UseEntraAuth = "true"
    Database__MaxPoolSize  = tostring(var.database.max_pool_size)
  }
}

resource "azurerm_container_app_environment" "main" {
  name                = "intelibill-${var.env}-env"
  resource_group_name = var.resource_group_name
  location            = var.location

  dynamic "identity" {
    for_each = var.enable_environment_identity ? [true] : []

    content {
      type = "SystemAssigned"
    }
  }

  workload_profile {
    name                  = "Consumption"
    workload_profile_type = "Consumption"
    minimum_count         = 0
    maximum_count         = 0
  }
}
