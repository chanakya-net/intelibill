locals {
  peer_signing_keys = {
    merchant-entitlement-signing  = module.workload_identities.identities.app.principal_id
    merchant-billing-signing      = module.workload_identities.identities.app.principal_id
    merchant-affiliation-signing  = module.workload_identities.identities.app.principal_id
    merchant-trial-signing        = module.workload_identities.identities.app.principal_id
    licensing-entitlement-signing = module.licensing_identities.identities.app.principal_id
  }

  merchant_origin  = "https://intelibill-${local.env}-api.internal.${module.environment_infrastructure.environment_default_domain}"
  licensing_origin = "https://${local.licensing_name}-api.internal.${module.environment_infrastructure.environment_default_domain}"

  merchant_entitlement_key  = azurerm_key_vault_key.peer_signing["merchant-entitlement-signing"]
  merchant_billing_key      = azurerm_key_vault_key.peer_signing["merchant-billing-signing"]
  merchant_affiliation_key  = azurerm_key_vault_key.peer_signing["merchant-affiliation-signing"]
  merchant_trial_key        = azurerm_key_vault_key.peer_signing["merchant-trial-signing"]
  licensing_entitlement_key = azurerm_key_vault_key.peer_signing["licensing-entitlement-signing"]

  merchant_peer_environment = {
    EntitlementDelivery__Enabled       = "true"
    EntitlementDelivery__PeerOrigin    = local.licensing_origin
    EntitlementDelivery__KeyVaultKeyId = local.merchant_entitlement_key.id
    # Activate one-way licence enforcement in Dev; set to "false" to pause new activations without releasing enforced shops.
    Licensing__EnforcementEnabled = "true"
    # Licensing retries an undelivered snapshot itself; this routine request only recovers one it gave up on.
    EntitlementDelivery__ReconciliationSeconds = "14400"
    # Licensing announces billing changes over one connection, so an open billing page does not poll.
    BillingChangeHints__Enabled                                                   = "true"
    BillingChangeHints__IdleRecheckSeconds                                        = "900"
    "EntitlementDelivery__PublicKeys__${local.licensing_entitlement_key.version}" = local.licensing_entitlement_key.public_key_pem
    MerchantBillingDelegation__LicensingOrigin                                    = local.licensing_origin
    MerchantBillingDelegation__KeyVaultKeyId                                      = local.merchant_billing_key.id
    ShopAffiliationDelivery__KeyVaultKeyId                                        = local.merchant_affiliation_key.id
    ShopTrialDelivery__KeyVaultKeyId                                              = local.merchant_trial_key.id
  }

  licensing_peer_environment = {
    EntitlementDelivery__Enabled                                                     = "true"
    EntitlementDelivery__PeerOrigin                                                  = local.merchant_origin
    EntitlementDelivery__KeyVaultKeyId                                               = local.licensing_entitlement_key.id
    "EntitlementDelivery__PublicKeys__${local.merchant_entitlement_key.version}"     = local.merchant_entitlement_key.public_key_pem
    "MerchantBillingVerification__PublicKeys__${local.merchant_billing_key.version}" = local.merchant_billing_key.public_key_pem
    "ShopAffiliationDelivery__PublicKeys__${local.merchant_affiliation_key.version}" = local.merchant_affiliation_key.public_key_pem
    "ShopTrialDelivery__PublicKeys__${local.merchant_trial_key.version}"             = local.merchant_trial_key.public_key_pem
  }
}

resource "azurerm_key_vault_key" "peer_signing" {
  for_each = local.peer_signing_keys

  name         = each.key
  key_vault_id = module.key_vault.id
  key_type     = "RSA"
  key_size     = 2048
  key_opts     = ["sign", "verify"]
}

resource "azurerm_role_assignment" "peer_signing" {
  for_each = local.peer_signing_keys

  scope                = "${module.key_vault.id}/keys/${azurerm_key_vault_key.peer_signing[each.key].name}"
  role_definition_name = "Key Vault Crypto User"
  principal_id         = each.value
}

output "peer_api_environment" {
  description = "Generated peer runtime settings. Contains public keys and references only."
  value = {
    merchant  = local.merchant_peer_environment
    licensing = local.licensing_peer_environment
  }
}
