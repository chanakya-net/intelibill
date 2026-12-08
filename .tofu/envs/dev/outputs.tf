output "identities" {
  description = "Runtime and migrator identities for Phase 7.3 and Phase 10"
  value       = module.workload_identities.identities
}

output "key_vault" {
  description = "Vault name and base URI for Phase 9 entry and Phase 10 references"
  value = {
    name               = module.key_vault.name
    id                 = module.key_vault.id
    vault_uri          = module.key_vault.vault_uri
    jwt_signing_key_id = module.key_vault.jwt_signing_key_id
  }
}

output "container_apps" {
  description = "Environment workload resources and outbound database firewall inputs"
  value = {
    environment = {
      name           = module.environment_infrastructure.environment_name
      id             = module.environment_infrastructure.environment_id
      default_domain = module.environment_infrastructure.environment_default_domain
    }
    api = {
      name = module.environment_infrastructure.api_name
      id   = module.environment_infrastructure.api_id
      fqdn = module.environment_infrastructure.api_fqdn
    }
    web = {
      name = module.environment_infrastructure.web_name
      id   = module.environment_infrastructure.web_id
      fqdn = module.environment_infrastructure.web_fqdn
    }
    migration_job = {
      name = module.environment_infrastructure.migration_job_name
      id   = module.environment_infrastructure.migration_job_id
    }
    outbound_ip_addresses           = module.environment_infrastructure.outbound_ip_addresses
    observability_secret_configured = module.environment_infrastructure.observability_secret_configured
  }
}

output "postgres" {
  description = "Dev PostgreSQL server and database names"
  value = {
    server_name = module.database.server_name
    fqdn        = module.database.fqdn
    databases   = module.database.database_names
  }
}

output "retained_container_apps_outbound_ips" {
  description = "Previously advertised addresses retained during a transition"
  value       = { dev = var.retained_container_apps_outbound_ips }
}

output "dns_name_servers" {
  description = "Authoritative nameservers when the dev root manages DNS"
  value       = var.domain_name == null ? null : module.dns[0].name_servers
}

output "tenant_files_storage" {
  description = "Dev private Azure Blob Storage account and container for merchant tenant files"
  value = {
    account_name   = azapi_resource.tenant_files_storage.name
    account_id     = azapi_resource.tenant_files_storage.id
    service_uri    = local.tenant_files_blob_uri
    container_name = local.tenant_files_container_name
  }
}

output "audit_storage" {
  description = "Dev Azure Storage account, WORM container, and rotator job for the Merchant audit trail"
  value = {
    account_name      = azapi_resource.audit_storage.name
    account_id        = azapi_resource.audit_storage.id
    blob_service_uri  = local.audit_blob_uri
    table_service_uri = local.audit_table_uri
    container_name    = local.audit_container_name
    table_name_prefix = local.audit_table_prefix
    retention_days    = var.audit_retention_days
    rotator_job_name  = azurerm_container_app_job.audit_table_rotator.name
    rotator_identity  = azurerm_user_assigned_identity.audit_rotator.name
  }
}
