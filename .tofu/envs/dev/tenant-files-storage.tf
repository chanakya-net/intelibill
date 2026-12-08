# Private Azure Blob Storage for merchant tenant files (async exports, Tally
# batches, GSTR-2B imports). Shared-key and anonymous access are disabled; the
# container is created through ARM and only the Merchant API managed identity
# holds container-scoped Storage Blob Data Contributor.
locals {
  tenant_files_container_name = "tenant-files"
  tenant_files_blob_uri       = "https://${azapi_resource.tenant_files_storage.name}.blob.core.windows.net"
}

resource "azapi_resource" "tenant_files_storage" {
  type      = "Microsoft.Storage/storageAccounts@2025-08-01"
  name      = var.tenant_files_storage_account_name
  parent_id = data.azurerm_resource_group.main.id
  location  = var.location
  tags      = { Environment = local.env, Purpose = "merchant-tenant-files" }

  body = {
    sku  = { name = "Standard_LRS" }
    kind = "StorageV2"
    properties = {
      supportsHttpsTrafficOnly = true
      allowBlobPublicAccess    = false
      allowSharedKeyAccess     = false
      minimumTlsVersion        = "TLS1_2"
    }
  }
}

resource "azapi_resource" "tenant_files_container" {
  type      = "Microsoft.Storage/storageAccounts/blobServices/containers@2025-08-01"
  name      = local.tenant_files_container_name
  parent_id = "${azapi_resource.tenant_files_storage.id}/blobServices/default"

  body = {
    properties = {
      publicAccess = "None"
    }
  }
}

# Category-first lifecycle retention: exports expire at 7d (+1d orphan grace),
# Tally batches at 90d (+1d orphan grace), and gstr2b-imports/ has no auto-delete
# rule so GST audit uploads stay retained.
resource "azapi_resource" "tenant_files_lifecycle" {
  type      = "Microsoft.Storage/storageAccounts/managementPolicies@2025-08-01"
  name      = "default"
  parent_id = azapi_resource.tenant_files_storage.id

  body = {
    properties = {
      policy = {
        rules = [
          {
            name    = "delete-expired-exports"
            enabled = true
            type    = "Lifecycle"
            definition = {
              filters = {
                blobTypes   = ["blockBlob"]
                prefixMatch = ["${local.tenant_files_container_name}/exports/"]
              }
              actions = {
                baseBlob = {
                  delete = {
                    # Merchant API caps FileStorage:ExportRetentionHours at 192 (8 days) to stay within this rule.
                    daysAfterCreationGreaterThan = 8
                  }
                }
              }
            }
          },
          {
            name    = "delete-expired-tally-batches"
            enabled = true
            type    = "Lifecycle"
            definition = {
              filters = {
                blobTypes   = ["blockBlob"]
                prefixMatch = ["${local.tenant_files_container_name}/tally-batches/"]
              }
              actions = {
                baseBlob = {
                  delete = {
                    daysAfterCreationGreaterThan = 91
                  }
                }
              }
            }
          },
        ]
      }
    }
  }

  depends_on = [azapi_resource.tenant_files_container]
}

resource "azurerm_role_assignment" "tenant_files_blob_contributor" {
  scope                = "${azapi_resource.tenant_files_storage.id}/blobServices/default/containers/${local.tenant_files_container_name}"
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = module.workload_identities.identities.app.principal_id

  depends_on = [azapi_resource.tenant_files_container]
}
