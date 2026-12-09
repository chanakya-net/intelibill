locals {
  env           = "dev"
  database_name = "intelibill_dev"
}

data "azurerm_resource_group" "main" {
  name = var.resource_group_name
}

data "azurerm_user_assigned_identity" "deploy" {
  name                = "id-gha-deploy-${local.env}"
  resource_group_name = data.azurerm_resource_group.main.name
}

data "azurerm_subscription" "current" {}

data "azurerm_role_definition" "container_app_deployer" {
  name  = "Intelibill Container App Deployer"
  scope = data.azurerm_subscription.current.id
}

module "workload_identities" {
  source = "../../modules/workload-identities"

  env                 = local.env
  resource_group_name = data.azurerm_resource_group.main.name
  location            = var.location
}

data "azurerm_client_config" "current" {}

module "key_vault" {
  source = "../../modules/key-vault"

  name                = var.key_vault_name
  resource_group_name = data.azurerm_resource_group.main.name
  location            = var.location
  tenant_id           = data.azurerm_client_config.current.tenant_id
  app_principal_id    = module.workload_identities.identities.app.principal_id

  secret_officer_object_ids = var.secret_officer_object_ids

  soft_delete_retention_days = 7
  purge_protection_enabled   = false
}

module "environment_infrastructure" {
  source = "../../modules/environment-infrastructure"

  env                         = local.env
  resource_group_name         = data.azurerm_resource_group.main.name
  location                    = var.location
  deploy_principal_id         = data.azurerm_user_assigned_identity.deploy.principal_id
  deploy_role_definition_id   = data.azurerm_role_definition.container_app_deployer.id
  app_identity                = module.workload_identities.identities.app
  migrator_identity           = module.workload_identities.identities.migrator
  key_vault                   = module.key_vault
  peer_environment            = local.merchant_peer_environment
  enable_environment_identity = true
  database = {
    host          = module.database.fqdn
    port          = 5432
    name          = local.database_name
    max_pool_size = 12
  }
  new_relic_otlp_endpoint       = "https://otlp.eu01.nr-data.net:4318"
  new_relic_service_name        = "Intelibill.Api.Dev"
  new_relic_api_key_secret_name = var.new_relic_api_key_secret_name
  api_log_minimum_level         = "Information"
  mail_delivery                 = local.merchant_mail_delivery
  hsn_service                   = local.merchant_hsn_service
  file_storage = {
    service_uri    = local.tenant_files_blob_uri
    container_name = local.tenant_files_container_name
  }
  audit_storage = {
    blob_service_uri      = local.audit_blob_uri
    table_service_uri     = local.audit_table_uri
    container_name        = local.audit_container_name
    table_name_prefix     = local.audit_table_prefix
    ship_interval_minutes = local.audit_ship_interval
  }
  bootstrap_image = var.bootstrap_image
  application_images = {
    api = lookup(local.deployed_app_images, "intelibill-${local.env}-api", var.bootstrap_image)
    web = lookup(local.deployed_app_images, "intelibill-${local.env}-web", var.bootstrap_image)
  }
}
