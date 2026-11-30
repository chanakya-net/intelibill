module "container_apps_egress" {
  source = "../../modules/container-apps-egress"

  advertised_outbound_ip_addresses = { dev = var.container_apps_outbound_ips }
  retained_outbound_ip_addresses   = { dev = var.retained_container_apps_outbound_ips }
}

module "database" {
  source = "../../modules/database"

  server_name           = var.postgres_server_name
  resource_group_name   = data.azurerm_resource_group.main.name
  location              = var.postgres_location
  tenant_id             = data.azurerm_client_config.current.tenant_id
  admin_object_id       = var.admin_object_id
  admin_principal_name  = var.admin_principal_name
  postgres_version      = "17"
  postgres_sku          = "B_Standard_B2s"
  storage_mb            = 32768
  storage_tier          = "P4"
  backup_retention_days = 7
  databases             = [local.database_name, local.licensing_database_name]
  allowed_ip_rules      = merge(var.allowed_ip_rules, module.container_apps_egress.allowed_ip_rules)
}

module "dns" {
  source = "../../modules/dns"
  count  = var.domain_name == null ? 0 : 1

  domain_name         = var.domain_name
  resource_group_name = data.azurerm_resource_group.main.name
}
