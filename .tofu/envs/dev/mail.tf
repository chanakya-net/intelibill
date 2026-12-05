locals {
  smtp_secret_names = {
    host_secret_name       = "dotplus-smtp-host"
    username_secret_name   = "dotplus-smtp-username"
    password_secret_name   = "dotplus-smtp-password"
    from_email_secret_name = "dotplus-smtp-from-email"
  }

  merchant_mail_delivery = merge(local.smtp_secret_names, {
    enabled                = var.enable_mail_delivery
    from_name              = "Intelibill Dev"
    outbox_key_secret_name = var.enable_mail_delivery ? "identity-mail-aes-key" : null
  })

  licensing_mail_secret_names = var.enable_mail_delivery ? {
    admin-mail-host = local.smtp_secret_names.host_secret_name
    admin-mail-user = local.smtp_secret_names.username_secret_name
    admin-mail-pass = local.smtp_secret_names.password_secret_name
    admin-mail-from = local.smtp_secret_names.from_email_secret_name
  } : {}

  licensing_mail_secret_environment = var.enable_mail_delivery ? {
    AdminMail__Host      = "admin-mail-host"
    AdminMail__Username  = "admin-mail-user"
    AdminMail__Password  = "admin-mail-pass"
    AdminMail__FromEmail = "admin-mail-from"
  } : {}

  licensing_mail_environment = var.enable_mail_delivery ? {
    AdminMail__Port         = "587"
    AdminMail__UseStartTls  = "true"
    AdminMail__LocalCapture = "false"
    AdminMail__FromName     = "InteliBill Provider Console"
  } : {}

  licensing_secret_uris = merge(
    local.console_secret_uris,
    { for alias, name in local.licensing_mail_secret_names : alias => "${module.key_vault.vault_uri}secrets/${name}" },
    { for alias in keys(local.razorpay_test_secret_references) : alias => "${azurerm_key_vault.licensing_console.vault_uri}secrets/${alias}" },
  )

  licensing_secret_environment = merge(
    { for alias, setting in local.console_secret_references : setting => alias },
    local.licensing_mail_secret_environment,
    { for alias, setting in local.razorpay_test_secret_references : setting => alias },
  )
}
