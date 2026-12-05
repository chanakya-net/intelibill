locals {
  razorpay_test_secret_references = {
    razorpay-test-key-id     = "Payments__Razorpay__KeyId"
    razorpay-test-key-secret = "Payments__Razorpay__KeySecret"
  }

  licensing_razorpay_test_environment = {
    Payments__Mode                           = "Razorpay"
    Payments__Razorpay__Environment          = "Test"
    Payments__Razorpay__AccountId            = "acc_Jo4ka1N2F4OO6g"
    Payments__Razorpay__ConfigurationVersion = "dev-test-v1"
    Payments__Razorpay__Currency             = "INR"
    Payments__Razorpay__Methods__0           = "netbanking"
    Payments__Razorpay__Methods__1           = "upi"
    Payments__Razorpay__Methods__2           = "card"
    Payments__Razorpay__MaxAmountPaise       = "1000000"
    Payments__Razorpay__AllowPartialPayment  = "false"
  }
}

resource "azurerm_role_assignment" "licensing_razorpay_test_secret" {
  for_each = local.razorpay_test_secret_references

  scope                = "${azurerm_key_vault.licensing_console.id}/secrets/${each.key}"
  role_definition_name = "Key Vault Secrets User"
  principal_id         = module.licensing_identities.identities.app.principal_id
}
