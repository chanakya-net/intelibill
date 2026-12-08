# Custom RBAC roles for the Merchant audit trail storage account. Defined in
# bootstrap because the Dev infrastructure apply identity can assign roles
# (Role Based Access Control Administrator) but cannot create role definitions.
# envs/dev discovers both roles through data sources and assigns them at the
# audit storage account scope.

# Append-only write and read access for the Merchant API identity. Withholding
# blobs/write, blobs/delete, entities/write, entities/update/action and
# entities/delete prevents the API from overwriting or deleting audit records,
# even against an unlocked Dev WORM container.
resource "azurerm_role_definition" "audit_writer" {
  name  = "Intelibill Audit Writer"
  scope = data.azurerm_subscription.current.id
  description = join(" ", [
    "Append-only write and read access to Merchant audit blobs and Table search entities.",
    "No overwrite, update, delete, or table management.",
  ])

  permissions {
    actions     = []
    not_actions = []

    data_actions = [
      "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/read",
      "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/add/action",
      "Microsoft.Storage/storageAccounts/tableServices/tables/entities/read",
      "Microsoft.Storage/storageAccounts/tableServices/tables/entities/add/action",
    ]

    not_data_actions = []
  }

  assignable_scopes = [data.azurerm_subscription.current.id]
}

# Table lifecycle rights only for the scheduled audit table rotator job. No
# entity or blob data actions are granted.
resource "azurerm_role_definition" "audit_table_rotator" {
  name        = "Intelibill Audit Table Rotator"
  scope       = data.azurerm_subscription.current.id
  description = "Create and delete daily Merchant audit search tables without any entity or blob data access."

  permissions {
    actions = [
      "Microsoft.Storage/storageAccounts/tableServices/tables/read",
      "Microsoft.Storage/storageAccounts/tableServices/tables/write",
      "Microsoft.Storage/storageAccounts/tableServices/tables/delete",
    ]

    not_actions      = []
    data_actions     = []
    not_data_actions = []
  }

  assignable_scopes = [data.azurerm_subscription.current.id]
}
