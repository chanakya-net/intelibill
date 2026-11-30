locals {
  console_mfa_key_id = "dev-v1"
  console_secret_references = {
    console-mfa-v1          = "AdminMfa__Keys__${local.console_mfa_key_id}"
    console-session-signing = "AdminSessions__SigningKey"
  }
  console_secret_uris = {
    for name in keys(local.console_secret_references) :
    name => "${azurerm_key_vault.licensing_console.vault_uri}secrets/${name}"
  }
  console_key_ring_directory = "/var/lib/intelibill/licensing-keys"
  console_key_ring_name      = "licensing-keys"
  console_key_ring_options   = "uid=1654,gid=1654,dir_mode=0700,file_mode=0600"
}

resource "azurerm_key_vault" "licensing_console" {
  name                       = "intellibill-ring1-lic-kv"
  resource_group_name        = data.azurerm_resource_group.main.name
  location                   = var.location
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  rbac_authorization_enabled = true
  soft_delete_retention_days = 7

  tags = { Environment = local.env, Purpose = "licensing-console-secrets" }
}

resource "azurerm_role_assignment" "licensing_console_secret" {
  for_each = local.console_secret_references

  scope                = "${azurerm_key_vault.licensing_console.id}/secrets/${each.key}"
  role_definition_name = "Key Vault Secrets User"
  principal_id         = module.licensing_identities.identities.app.principal_id
}

resource "azapi_resource" "licensing_key_ring_account" {
  type      = "Microsoft.Storage/storageAccounts@2025-08-01"
  name      = "intelibilldevdpkeys"
  parent_id = data.azurerm_resource_group.main.id
  location  = var.location
  tags      = { Environment = local.env, Purpose = "licensing-data-protection" }

  body = {
    sku  = { name = "Standard_LRS" }
    kind = "StorageV2"
    properties = {
      supportsHttpsTrafficOnly = true
      allowBlobPublicAccess    = false
      allowSharedKeyAccess     = false
      minimumTlsVersion        = "TLS1_2"
      azureFilesIdentityBasedAuthentication = {
        directoryServiceOptions = "None"
        smbOAuthSettings        = { isSmbOAuthEnabled = true }
      }
    }
  }
}

resource "azurerm_storage_share" "licensing_keys" {
  name               = local.console_key_ring_name
  storage_account_id = azapi_resource.licensing_key_ring_account.id
  enabled_protocol   = "SMB"
  quota              = 1
}

resource "azurerm_role_assignment" "licensing_keys_smb" {
  scope                = azapi_resource.licensing_key_ring_account.id
  role_definition_name = "Storage File Data SMB MI Admin"
  principal_id         = module.environment_infrastructure.environment_principal_id
}

resource "azapi_resource" "licensing_keys_mount" {
  type                      = "Microsoft.App/managedEnvironments/storages@2026-03-02-preview"
  name                      = local.console_key_ring_name
  parent_id                 = module.environment_infrastructure.environment_id
  schema_validation_enabled = false # The embedded schema lacks SMB managed identity.

  body = {
    properties = {
      azureFile = {
        accountName = azapi_resource.licensing_key_ring_account.name
        shareName   = azurerm_storage_share.licensing_keys.name
        accessMode  = "ReadWrite"
        identity    = "system"
      }
    }
  }

  depends_on = [azurerm_role_assignment.licensing_keys_smb]
}
