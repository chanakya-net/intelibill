variable "env" {
  description = "Deployment environment"
  type        = string

  validation {
    condition     = contains(["dev", "prod"], var.env)
    error_message = "env must be either dev or prod."
  }
}

variable "resource_group_name" {
  description = "Resource group containing the environment infrastructure"
  type        = string
}

variable "location" {
  description = "Azure region"
  type        = string
}

variable "deploy_principal_id" {
  description = "Object ID of the environment deployment principal"
  type        = string
}

variable "deploy_role_definition_id" {
  description = "Resource ID of the role granted to the deployment principal"
  type        = string
}

variable "app_identity" {
  description = "Existing application user-assigned identity"
  type = object({
    id           = string
    name         = string
    client_id    = string
    principal_id = string
  })
}

variable "migrator_identity" {
  description = "Existing migration user-assigned identity"
  type = object({
    id           = string
    name         = string
    client_id    = string
    principal_id = string
  })
}

variable "key_vault" {
  description = "Existing environment Key Vault contract"
  type = object({
    id                         = string
    vault_uri                  = string
    jwt_signing_key_id         = string
    jwt_validation_public_keys = optional(map(string), {})
  })
}

variable "database" {
  description = "Environment PostgreSQL connection contract"
  type = object({
    host          = string
    port          = number
    name          = string
    max_pool_size = number
  })
}

variable "peer_environment" {
  description = "Internal HTTPS origins, versioned signing key IDs, and peer public keys for the application"
  type        = map(string)
  default     = {}
  nullable    = false
}

variable "enable_environment_identity" {
  description = "Enable the Container Apps environment identity for mounting Azure Files"
  type        = bool
  default     = false
}

variable "new_relic_otlp_endpoint" {
  description = "New Relic OTLP HTTP/protobuf base endpoint"
  type        = string
  default     = "https://otlp.nr-data.net:4318"

  validation {
    condition = contains([
      "https://otlp.nr-data.net:4318",
      "https://otlp.eu01.nr-data.net:4318",
      "https://otlp.jp.nr-data.net:4318",
    ], var.new_relic_otlp_endpoint)
    error_message = "new_relic_otlp_endpoint must be an approved New Relic regional OTLP HTTP/protobuf endpoint."
  }
}

variable "new_relic_service_name" {
  description = "Service name attached to Merchant API telemetry in New Relic"
  type        = string
  default     = "Intelibill.Api"
  nullable    = false

  validation {
    condition     = trimspace(var.new_relic_service_name) != ""
    error_message = "new_relic_service_name must contain a service name."
  }
}

variable "api_log_minimum_level" {
  description = "Merchant API minimum Serilog level. Null uses the API configuration."
  type        = string
  default     = null

  validation {
    condition = var.api_log_minimum_level == null ? true : contains(
      ["Verbose", "Debug", "Information", "Warning", "Error", "Fatal"], var.api_log_minimum_level
    )
    error_message = "api_log_minimum_level must be null or a Serilog event level."
  }
}

variable "new_relic_api_key_secret_name" {
  description = "Optional single Key Vault secret-name segment containing the New Relic API key"
  type        = string
  default     = null
  nullable    = true

  validation {
    condition = (
      var.new_relic_api_key_secret_name == null ?
      true :
      can(regex("^[0-9A-Za-z-]{1,127}$", var.new_relic_api_key_secret_name))
    )
    error_message = "new_relic_api_key_secret_name must be null or a 1-127 character Key Vault secret name containing only letters, numbers, and hyphens."
  }
}

variable "mail_delivery" {
  description = "Optional authenticated STARTTLS mail transport. Supply only Key Vault secret names; values are entered out of band."
  type = object({
    enabled                = optional(bool, false)
    port                   = optional(number, 587)
    use_start_tls          = optional(bool, true)
    from_name              = optional(string, "Intelibill")
    host_secret_name       = optional(string)
    username_secret_name   = optional(string)
    password_secret_name   = optional(string)
    from_email_secret_name = optional(string)
    outbox_key_secret_name = optional(string)
  })
  default  = {}
  nullable = false

  validation {
    condition = alltrue([
      for name in [
        var.mail_delivery.host_secret_name,
        var.mail_delivery.username_secret_name,
        var.mail_delivery.password_secret_name,
        var.mail_delivery.from_email_secret_name,
        var.mail_delivery.outbox_key_secret_name,
      ] :
      name == null ? true : can(regex("^[0-9A-Za-z-]{1,127}$", name))
    ])
    error_message = "Mail secret names must be null or a single 1-127 character Key Vault name containing only letters, numbers, and hyphens."
  }

  validation {
    condition = (
      var.mail_delivery.port >= 1 && var.mail_delivery.port <= 65535 &&
      var.mail_delivery.port == floor(var.mail_delivery.port)
    )
    error_message = "Mail port must be an integer between 1 and 65535."
  }

  validation {
    condition = !var.mail_delivery.enabled || (
      var.mail_delivery.use_start_tls &&
      length(trimspace(var.mail_delivery.from_name)) > 0 &&
      var.mail_delivery.host_secret_name != null &&
      var.mail_delivery.username_secret_name != null &&
      var.mail_delivery.password_secret_name != null &&
      var.mail_delivery.from_email_secret_name != null &&
      var.mail_delivery.outbox_key_secret_name != null
    )
    error_message = "Enabled mail requires STARTTLS, a sender display name, four SMTP secret names, and a persistent outbox key secret name."
  }
}

variable "hsn_service" {
  description = "Optional HSN finder connection for the API: plain internal base URL (or Key Vault secret name) and the shared X-Api-Key secret name."
  type = object({
    base_url             = optional(string)
    base_url_secret_name = optional(string)
    api_key_secret_name  = string
  })
  default  = null
  nullable = true

  validation {
    condition = var.hsn_service == null ? true : (
      can(regex("^[0-9A-Za-z-]{1,127}$", var.hsn_service.api_key_secret_name)) &&
      ((var.hsn_service.base_url != null) != (var.hsn_service.base_url_secret_name != null)) &&
      (var.hsn_service.base_url == null ? true : can(regex("^https://[^\\s/]+$", var.hsn_service.base_url))) &&
      (var.hsn_service.base_url_secret_name == null ? true : can(regex("^[0-9A-Za-z-]{1,127}$", var.hsn_service.base_url_secret_name)))
    )
    error_message = "hsn_service requires a valid api_key_secret_name and exactly one of an https base_url or a valid base_url_secret_name."
  }
}

variable "file_storage" {
  description = "Optional Azure Blob Storage contract for merchant tenant files (authenticated via the app managed identity)"
  type = object({
    service_uri    = string
    container_name = string
  })
  default  = null
  nullable = true

  validation {
    condition = var.file_storage == null ? true : (
      can(regex("^https://[^\\s/]+$", var.file_storage.service_uri)) &&
      can(regex("^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]$", var.file_storage.container_name)) &&
      !can(regex("--", var.file_storage.container_name))
    )
    error_message = "file_storage requires an https service_uri without a path and a 3-63 char lowercase container_name."
  }
}

variable "audit_storage" {
  description = "Optional Azure Blob and Table Storage contract for the Merchant audit trail (authenticated via the app managed identity)"
  type = object({
    blob_service_uri      = string
    table_service_uri     = string
    container_name        = optional(string, "audit")
    table_name_prefix     = optional(string, "audit")
    ship_interval_minutes = optional(number, 15)
  })
  default  = null
  nullable = true

  validation {
    condition = var.audit_storage == null ? true : (
      can(regex("^https://[^\\s/]+$", var.audit_storage.blob_service_uri)) &&
      can(regex("^https://[^\\s/]+$", var.audit_storage.table_service_uri)) &&
      can(regex("^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]$", var.audit_storage.container_name)) &&
      !can(regex("--", var.audit_storage.container_name)) &&
      can(regex("^[A-Za-z][A-Za-z0-9]{0,54}$", var.audit_storage.table_name_prefix)) &&
      var.audit_storage.ship_interval_minutes >= 1 &&
      var.audit_storage.ship_interval_minutes <= 60 &&
      var.audit_storage.ship_interval_minutes == floor(var.audit_storage.ship_interval_minutes)
    )
    error_message = <<-EOT
      audit_storage requires https blob and table service URIs without paths,
      a 3-63 char lowercase container_name, an alphanumeric table_name_prefix
      starting with a letter, and an integer ship_interval_minutes between 1 and 60.
    EOT
  }
}

variable "bootstrap_image" {
  description = "Immutable public multi-architecture image used until pipelines publish application images"
  type        = string

  validation {
    condition     = can(regex("@sha256:[0-9a-f]{64}$", var.bootstrap_image))
    error_message = "bootstrap_image must end in a lowercase sha256 digest."
  }
}

variable "application_images" {
  description = "Current API and web images to preserve when applying infrastructure"
  type = object({
    api = optional(string)
    web = optional(string)
  })
  default = {}
}
