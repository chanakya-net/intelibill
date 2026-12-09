variable "subscription_id" {
  description = "Azure subscription"
  type        = string
}

variable "resource_group_name" {
  description = "The single resource group, created in bootstrap"
  type        = string
}

variable "location" {
  description = "Azure region for Dev workloads other than PostgreSQL"
  type        = string
  default     = "centralindia"
}

variable "postgres_location" {
  description = "Azure region for the Dev PostgreSQL Flexible Server"
  type        = string
  default     = "indiasouthcentral"
}

variable "secret_officer_object_ids" {
  description = <<-EOT
    Object IDs allowed to write secret values by hand. Key Vault's
    data plane is not implied by Owner on the subscription, so without an entry
    here `az keyvault secret set` is denied. Find yours with
    `az ad signed-in-user show --query id -o tsv`.
  EOT
  type        = list(string)
  default     = []
}

variable "bootstrap_image" {
  description = "Digest-pinned bootstrap image; deployment pipelines later own workload image changes"
  type        = string
  default     = "ghcr.io/mendhak/http-https-echo@sha256:0fefe04350131d7bb28355e3bf037062643e45f4a8a32f23679529e1b09d8ce4"
}

variable "new_relic_api_key_secret_name" {
  description = "Out-of-band Key Vault secret name, or null for first-time provisioning before the key exists"
  type        = string
  default     = "new-relic-api-key"
}

variable "enable_mail_delivery" {
  description = "Attach the Dev SMTP references. Set false for first-time placeholder provisioning before Key Vault is populated."
  type        = bool
  default     = true
  nullable    = false
}

variable "enable_hsn_finder_secrets" {
  description = "Attach the HSN finder Key Vault references to it and to the Merchant API. Set false only for first-time placeholder provisioning before the hsn-* secrets exist."
  type        = bool
  default     = true
  nullable    = false
}

variable "hsn_ai_endpoint" {
  description = "Optional plain-text OpenAI-compatible base URL for HSN finder. When set, replaces the hsn-ai-endpoint Key Vault secret reference."
  type        = string
  default     = null
  nullable    = true
}

variable "hsn_ai_model" {
  description = "Optional plain-text AI model name for HSN finder. When set, replaces the hsn-ai-model Key Vault secret reference."
  type        = string
  default     = null
  nullable    = true
}

variable "gst_lookup_provider" {
  description = "GST registration provider selected by the GST Info Finder."
  type        = string
  default     = "IndiaCos"
  nullable    = false

  validation {
    condition     = contains(["IndiaCos", "GstinApi"], var.gst_lookup_provider)
    error_message = "gst_lookup_provider must be IndiaCos or GstinApi."
  }
}

variable "postgres_server_name" {
  description = "Globally unique name for the dev PostgreSQL server"
  type        = string
}

variable "key_vault_name" {
  description = "Globally unique name for the dev Key Vault"
  type        = string
}

variable "admin_object_id" {
  description = "Entra object ID of the PostgreSQL administrator"
  type        = string
}

variable "admin_principal_name" {
  description = "UPN of the PostgreSQL administrator"
  type        = string
}

variable "container_apps_outbound_ips" {
  description = "Live dev Container Apps outbound IPv4 addresses. Use an empty set for the initial placeholder workloads."
  type        = set(string)
  default     = []
}

variable "retained_container_apps_outbound_ips" {
  description = "Previously advertised dev IPv4 addresses retained during an approved topology transition"
  type        = set(string)
  default     = []
}

variable "allowed_ip_rules" {
  description = "Temporary reviewed operator rules, each scoped to one IPv4 address"
  type        = map(object({ start_ip = string, end_ip = string }))
  default     = {}

  validation {
    condition = alltrue([
      for rule in values(var.allowed_ip_rules) :
      rule.start_ip == rule.end_ip && can(cidrnetmask("${rule.start_ip}/32"))
    ])
    error_message = "Each operator firewall rule must contain one exact IPv4 address."
  }
}

variable "domain_name" {
  description = "Optional DNS zone for dev"
  type        = string
  default     = null
}

variable "tenant_files_storage_account_name" {
  description = "Globally unique name for the dev tenant-files Azure Storage Account (3-24 lowercase letters and digits)"
  type        = string
  default     = "intelibilldevfiles"
  nullable    = false

  validation {
    condition     = can(regex("^[a-z0-9]{3,24}$", var.tenant_files_storage_account_name))
    error_message = "tenant_files_storage_account_name must be 3-24 lowercase letters and numbers."
  }
}

variable "audit_storage_account_name" {
  description = "Globally unique name for the dev Merchant audit trail Azure Storage Account (3-24 lowercase letters and digits)"
  type        = string
  default     = "intelibilldevaudit"
  nullable    = false

  validation {
    condition     = can(regex("^[a-z0-9]{3,24}$", var.audit_storage_account_name))
    error_message = "audit_storage_account_name must be 3-24 lowercase letters and numbers."
  }
}

variable "audit_storage_replication" {
  description = <<-EOT
    Azure Storage SKU name for the audit trail account (Dev uses Standard_LRS;
    production chooses Standard_ZRS or Standard_GRS).
  EOT
  type        = string
  default     = "Standard_LRS"
  nullable    = false

  validation {
    condition     = contains(["Standard_LRS", "Standard_ZRS", "Standard_GRS", "Standard_GZRS"], var.audit_storage_replication)
    error_message = "audit_storage_replication must be Standard_LRS, Standard_ZRS, Standard_GRS, or Standard_GZRS."
  }
}

variable "audit_retention_days" {
  description = <<-EOT
    Container-level WORM retention period in days (Dev keeps 1 day unlocked so
    Dev stays rebuildable; production uses 2920 days).
  EOT
  type        = number
  default     = 1
  nullable    = false

  validation {
    condition = (
      var.audit_retention_days >= 1 &&
      var.audit_retention_days <= 3650 &&
      var.audit_retention_days == floor(var.audit_retention_days)
    )
    error_message = "audit_retention_days must be an integer between 1 and 3650."
  }
}
