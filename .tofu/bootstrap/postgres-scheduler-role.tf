resource "azurerm_role_definition" "postgres_scheduler" {
  name        = "Intelibill Dev PostgreSQL Scheduler"
  scope       = azurerm_resource_group.shared.id
  description = "Read, start, and stop Dev PostgreSQL compute."

  permissions {
    actions = [
      "Microsoft.DBforPostgreSQL/flexibleServers/read",
      "Microsoft.DBforPostgreSQL/flexibleServers/start/action",
      "Microsoft.DBforPostgreSQL/flexibleServers/stop/action",
    ]
  }

  assignable_scopes = [azurerm_resource_group.shared.id]
}
