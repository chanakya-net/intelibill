locals {
  # The GitHub environment subject gates both infrastructure and app deployment.
  environments = toset(["dev"])
  state_layers = local.environments

  oidc_issuer   = "https://token.actions.githubusercontent.com"
  oidc_audience = ["api://AzureADTokenExchange"]
}

# --- Plan: read-only, pull requests -----------------------------------------
# One identity for every PR plan. Fork pull requests must never reach it: a plan
# cannot mutate Azure, but it reads state, and state describes everything.
resource "azurerm_user_assigned_identity" "plan" {
  name                = "id-gha-plan"
  resource_group_name = azurerm_resource_group.shared.name
  location            = var.location
}

resource "azurerm_federated_identity_credential" "plan" {
  name      = "gha-plan"
  parent_id = azurerm_user_assigned_identity.plan.id
  audience  = local.oidc_audience
  issuer    = local.oidc_issuer
  subject   = "repo:${var.github_repository}:pull_request"
}

resource "azurerm_federated_identity_credential" "plan_main" {
  name      = "gha-plan-main"
  parent_id = azurerm_user_assigned_identity.plan.id
  audience  = local.oidc_audience
  issuer    = local.oidc_issuer
  subject   = "repo:${var.github_repository}:ref:refs/heads/main"
}

# The approval job can apply only through the Dev infrastructure environment.
resource "azurerm_user_assigned_identity" "infra_apply" {
  name                = "id-gha-infra-apply"
  resource_group_name = azurerm_resource_group.shared.name
  location            = var.location
}

resource "azurerm_federated_identity_credential" "infra_apply" {
  for_each  = local.environments
  name      = "gha-infra-apply-${each.key}"
  parent_id = azurerm_user_assigned_identity.infra_apply.id
  audience  = local.oidc_audience
  issuer    = local.oidc_issuer
  subject   = "repo:${var.github_repository}:environment:${each.key}-infra"
}

# Application deployment uses resource-scoped grants assigned by the dev root.
resource "azurerm_user_assigned_identity" "deploy" {
  for_each            = local.environments
  name                = "id-gha-deploy-${each.key}"
  resource_group_name = azurerm_resource_group.shared.name
  location            = var.location
}

resource "azurerm_federated_identity_credential" "deploy" {
  for_each  = local.environments
  name      = "gha-deploy-${each.key}"
  parent_id = azurerm_user_assigned_identity.deploy[each.key].id
  audience  = local.oidc_audience
  issuer    = local.oidc_issuer
  subject   = "repo:${var.github_repository}:environment:${each.key}"
}
