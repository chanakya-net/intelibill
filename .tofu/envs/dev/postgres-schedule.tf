locals {
  # IST is UTC+05:30 year-round.
  postgres_schedule_utc = { stop = "20:00", start = "04:30" }
  postgres_schedule_day = formatdate("YYYY-MM-DD", plantimestamp())
  postgres_schedule_today = {
    for action, utc_time in local.postgres_schedule_utc :
    action => "${local.postgres_schedule_day}T${utc_time}:00Z"
  }
  # Azure needs five minutes of lead time. Leave room for plan review and apply.
  postgres_schedule_earliest = timeadd(plantimestamp(), "30m")
}

data "azurerm_role_definition" "postgres_scheduler" {
  name  = "Intelibill Dev PostgreSQL Scheduler"
  scope = data.azurerm_resource_group.main.id
}

resource "azurerm_automation_account" "postgres" {
  name                         = "intelibill-dev-postgres"
  resource_group_name          = data.azurerm_resource_group.main.name
  location                     = var.location
  sku_name                     = "Basic"
  local_authentication_enabled = false

  identity {
    type = "SystemAssigned"
  }
}

resource "azurerm_role_assignment" "postgres_scheduler" {
  scope                            = module.database.server_id
  role_definition_id               = data.azurerm_role_definition.postgres_scheduler.id
  principal_id                     = azurerm_automation_account.postgres.identity[0].principal_id
  skip_service_principal_aad_check = true
}

resource "azurerm_automation_runtime_environment" "postgres" {
  name                  = "postgres-powershell"
  automation_account_id = azurerm_automation_account.postgres.id
  location              = azurerm_automation_account.postgres.location
  runtime_language      = "PowerShell"
  runtime_version       = "7.4"
}

resource "azurerm_automation_runbook" "postgres" {
  name                     = "Set-DevPostgresCompute"
  resource_group_name      = azurerm_automation_account.postgres.resource_group_name
  location                 = azurerm_automation_account.postgres.location
  automation_account_name  = azurerm_automation_account.postgres.name
  runtime_environment_name = azurerm_automation_runtime_environment.postgres.name
  runbook_type             = "PowerShell"
  log_progress             = false
  log_verbose              = false
  content                  = file("${path.module}/runbooks/Set-DevPostgresCompute.ps1")
}

resource "azurerm_automation_schedule" "postgres" {
  for_each = local.postgres_schedule_utc

  name                    = "postgres-${each.key}-${replace(each.value, ":", "")}-utc"
  resource_group_name     = azurerm_automation_account.postgres.resource_group_name
  automation_account_name = azurerm_automation_account.postgres.name
  frequency               = "Day"
  interval                = 1
  timezone                = "Etc/UTC"
  start_time = (
    timecmp(local.postgres_schedule_today[each.key], local.postgres_schedule_earliest) > 0
    ? local.postgres_schedule_today[each.key]
    : timeadd(local.postgres_schedule_today[each.key], "24h")
  )

  lifecycle {
    # A new first date is only needed when creating the schedule. Changing its hour replaces it via the name.
    ignore_changes = [start_time]
  }
}

resource "azurerm_automation_job_schedule" "postgres" {
  for_each = azurerm_automation_schedule.postgres

  resource_group_name     = azurerm_automation_account.postgres.resource_group_name
  automation_account_name = azurerm_automation_account.postgres.name
  schedule_name           = each.value.name
  runbook_name            = azurerm_automation_runbook.postgres.name

  parameters = {
    action           = each.key
    serverresourceid = module.database.server_id
  }

  depends_on = [azurerm_role_assignment.postgres_scheduler]
}
