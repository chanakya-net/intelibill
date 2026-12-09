mock_provider "azapi" {
  mock_data "azapi_resource_list" {
    defaults = { output = { apps = [] } }
  }
}

mock_provider "azurerm" {
  mock_resource "azurerm_postgresql_flexible_server" {
    defaults = {
      id   = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.DBforPostgreSQL/flexibleServers/intellibill-close-ring1-pg-hyd"
      fqdn = "intellibill-close-ring1-pg-hyd.postgres.database.azure.com"
    }
  }
}

variables {
  resource_group_name  = "intellibill-close-ring1"
  postgres_server_name = "intellibill-close-ring1-pg-hyd"
  key_vault_name       = "intellibill-ring1-dev-kv"
  enable_mail_delivery = false
  admin_object_id      = "00000000-0000-0000-0000-000000000009"
  admin_principal_name = "operator@example.com"
}

override_data {
  target = data.azurerm_resource_group.main
  values = {
    id       = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1"
    location = "centralindia"
  }
}

override_data {
  target = data.azurerm_client_config.current
  values = {
    tenant_id = "00000000-0000-0000-0000-000000000002"
  }
}

override_data {
  target = data.azurerm_user_assigned_identity.deploy
  values = {
    id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-gha-deploy-dev"
    principal_id = "00000000-0000-0000-0000-000000000003"
  }
}

override_data {
  target = data.azurerm_subscription.current
  values = {
    id              = "/subscriptions/00000000-0000-0000-0000-000000000001"
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }
}

override_data {
  target = data.azurerm_role_definition.container_app_deployer
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/providers/Microsoft.Authorization/roleDefinitions/00000000-0000-0000-0000-000000000004"
  }
}

override_data {
  target = data.azurerm_role_definition.audit_writer
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/providers/Microsoft.Authorization/roleDefinitions/00000000-0000-0000-0000-000000000015"
  }
}

override_data {
  target = data.azurerm_role_definition.audit_table_rotator
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/providers/Microsoft.Authorization/roleDefinitions/00000000-0000-0000-0000-000000000016"
  }
}

override_module {
  target = module.workload_identities
  outputs = {
    identities = {
      app = {
        id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-intelibill-app-dev"
        name         = "id-intelibill-app-dev"
        client_id    = "00000000-0000-0000-0000-000000000005"
        principal_id = "00000000-0000-0000-0000-000000000006"
      }
      migrator = {
        id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-intelibill-migrator-dev"
        name         = "id-intelibill-migrator-dev"
        client_id    = "00000000-0000-0000-0000-000000000007"
        principal_id = "00000000-0000-0000-0000-000000000008"
      }
    }
  }
}

override_module {
  target = module.key_vault
  outputs = {
    name                       = "kv-intelibill-dev"
    id                         = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.KeyVault/vaults/kv-intelibill-dev"
    vault_uri                  = "https://kv-intelibill-dev.vault.azure.net/"
    jwt_signing_key_id         = "https://kv-intelibill-dev.vault.azure.net/secrets/jwt-signing-key"
    jwt_validation_public_keys = { "version1" = "merchant-public-pem" }
  }
}

override_resource {
  target = module.environment_infrastructure.azurerm_container_app_environment.main
  values = {
    id             = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/managedEnvironments/cae-intelibill-dev"
    default_domain = "cae-intelibill-dev.centralindia.azurecontainerapps.io"
    identity = {
      principal_id = "00000000-0000-0000-0000-000000000013"
    }
  }
}

override_resource {
  target = azapi_resource.licensing_key_ring_account
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.Storage/storageAccounts/intelibilldevdpkeys"
  }
}

override_resource {
  target = azapi_resource.tenant_files_storage
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.Storage/storageAccounts/intelibilldevfiles"
  }
}

override_resource {
  target = azapi_resource.audit_storage
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.Storage/storageAccounts/intelibilldevaudit"
  }
}

override_resource {
  target = azapi_resource.audit_container
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.Storage/storageAccounts/intelibilldevaudit/blobServices/default/containers/audit"
  }
}

override_resource {
  target = azurerm_user_assigned_identity.audit_rotator
  values = {
    id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-audit-rotator-dev"
    client_id    = "00000000-0000-0000-0000-000000000017"
    principal_id = "00000000-0000-0000-0000-000000000018"
  }
}

override_resource {
  target = azurerm_container_app_job.audit_table_rotator
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/jobs/intelibill-dev-audit-rotator"
  }
}

override_resource {
  target = azurerm_key_vault.licensing_console
  values = {
    id        = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.KeyVault/vaults/intellibill-ring1-lic-kv"
    vault_uri = "https://intellibill-ring1-lic-kv.vault.azure.net/"
  }
}

override_resource {
  target = module.environment_infrastructure.azurerm_container_app.api
  values = {
    id                    = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/containerApps/ca-intelibill-api-dev"
    outbound_ip_addresses = ["192.0.2.10"]
  }
}

override_resource {
  target = module.environment_infrastructure.azurerm_container_app.web
  values = {
    id                    = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/containerApps/ca-intelibill-web-dev"
    outbound_ip_addresses = ["192.0.2.11"]
  }
}

override_resource {
  target = module.environment_infrastructure.azurerm_container_app_job.migrate
  values = {
    id                    = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/jobs/caj-intelibill-migrate-dev"
    outbound_ip_addresses = ["192.0.2.12"]
  }
}

override_resource {
  target = module.licensing_identities.azurerm_user_assigned_identity.app
  values = {
    id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-licensing-app-dev"
    principal_id = "00000000-0000-0000-0000-000000000012"
  }
}

override_resource {
  target = module.licensing_identities.azurerm_user_assigned_identity.migrator
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-licensing-migrator-dev"
  }
}

override_resource {
  target = azurerm_container_app.licensing["api"]
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/containerApps/intelibill-dev-licensing-api"
  }
}

override_resource {
  target = azurerm_container_app.licensing["web"]
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/containerApps/intelibill-dev-licensing-web"
  }
}

override_resource {
  target = azurerm_container_app_job.licensing_migrate
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/jobs/intelibill-dev-licensing-migrate"
  }
}

override_resource {
  target = azurerm_user_assigned_identity.hsn_finder
  values = {
    id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-hsn-finder-app-dev"
    principal_id = "00000000-0000-0000-0000-000000000014"
  }
}

override_resource {
  target = azurerm_container_app.hsn_finder
  values = {
    id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.App/containerApps/intelibill-dev-hsn-finder"
  }
}

run "peer_signing_keeps_api_keys_and_receiver_trust_separate" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  override_resource {
    target = azurerm_key_vault_key.peer_signing["merchant-entitlement-signing"]
    values = {
      id             = "https://kv-intelibill-dev.vault.azure.net/keys/merchant-entitlement-signing/merchant-version"
      version        = "merchant-version"
      public_key_pem = "merchant-public-key"
    }
  }

  override_resource {
    target = azurerm_key_vault_key.peer_signing["licensing-entitlement-signing"]
    values = {
      id             = "https://kv-intelibill-dev.vault.azure.net/keys/licensing-entitlement-signing/licensing-version"
      version        = "licensing-version"
      public_key_pem = "licensing-public-key"
    }
  }

  assert {
    condition = alltrue([
      for name, key in azurerm_key_vault_key.peer_signing :
      key.key_type == "RSA" && key.key_size == 2048 && toset(key.key_opts) == toset(["sign", "verify"]) &&
      azurerm_role_assignment.peer_signing[name].scope == "${module.key_vault.id}/keys/${name}" &&
      azurerm_role_assignment.peer_signing[name].principal_id == (
        startswith(name, "merchant-") ? module.workload_identities.identities.app.principal_id :
        module.licensing_identities.identities.app.principal_id
      )
    ]) && length(azurerm_key_vault_key.peer_signing) == 5
    error_message = "Each purpose must have its own RSA signing key and key-scoped sender identity."
  }

  assert {
    condition = (
      local.merchant_peer_environment["EntitlementDelivery__KeyVaultKeyId"] == local.merchant_entitlement_key.id &&
      local.licensing_peer_environment["EntitlementDelivery__KeyVaultKeyId"] == local.licensing_entitlement_key.id &&
      local.merchant_peer_environment["EntitlementDelivery__PublicKeys__licensing-version"] == "licensing-public-key" &&
      local.licensing_peer_environment["EntitlementDelivery__PublicKeys__merchant-version"] == "merchant-public-key" &&
      local.licensing_peer_environment["MerchantBillingVerification__PublicKeys__${local.merchant_billing_key.version}"] ==
      local.merchant_billing_key.public_key_pem &&
      local.licensing_peer_environment["ShopAffiliationDelivery__PublicKeys__${local.merchant_affiliation_key.version}"] ==
      local.merchant_affiliation_key.public_key_pem &&
      local.licensing_peer_environment["ShopTrialDelivery__PublicKeys__${local.merchant_trial_key.version}"] ==
      local.merchant_trial_key.public_key_pem
    )
    error_message = "Each receiver must trust its peer's exact key version for the intended purpose."
  }

  assert {
    condition = (
      { for env in module.environment_infrastructure.resolved_contract.api.env : env.name => env.value }[
        "EntitlementDelivery__PeerOrigin"
      ] == "https://intelibill-dev-licensing-api.internal.cae-intelibill-dev.centralindia.azurecontainerapps.io" &&
      { for env in azurerm_container_app.licensing["api"].template[0].container[0].env : env.name => env.value }[
        "EntitlementDelivery__PeerOrigin"
      ] == "https://intelibill-dev-api.internal.cae-intelibill-dev.centralindia.azurecontainerapps.io" &&
      { for env in module.environment_infrastructure.resolved_contract.api.env : env.name => env.value }[
        "Licensing__EnforcementEnabled"
      ] == "true"
    )
    error_message = "The API containers must use each other's internal HTTPS origins and enable licence enforcement in Dev."
  }
}

run "dev_replaces_signed_polling_between_the_apis" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = (
      azurerm_container_app.licensing["api"].template[0].min_replicas == 1 &&
      azurerm_container_app.licensing["web"].template[0].min_replicas == 1
    )
    error_message = "The Licensing API runs deadline timers with no inbound request, and Dev keeps the Console warm, so both keep one replica."
  }

  assert {
    condition = (
      azurerm_container_app.licensing["api"].template[0].container[0].cpu == 0.5 &&
      azurerm_container_app.licensing["api"].template[0].container[0].memory == "1Gi" &&
      azurerm_container_app.licensing["web"].template[0].container[0].cpu == 0.25 &&
      azurerm_container_app.licensing["web"].template[0].container[0].memory == "0.5Gi"
    )
    error_message = "The Licensing API must use 0.5 vCPU / 1 GiB while the Console remains at the consumption floor."
  }

  assert {
    condition = alltrue([
      for name, value in {
        Notifications__ChangeDriven         = "true"
        Notifications__IntervalMilliseconds = "60000"
        Notifications__SweepIntervalMinutes = "720"
      } :
      { for env in azurerm_container_app.licensing["api"].template[0].container[0].env : env.name => env.value }[name] == value
    ])
    error_message = "Dev plans licence reminders from changes and due times, checking once a minute with a 12-hour safety sweep."
  }

  assert {
    condition = alltrue([
      for name, value in {
        EntitlementDelivery__ReconciliationSeconds = "14400"
        BillingChangeHints__Enabled                = "true"
        BillingChangeHints__IdleRecheckSeconds     = "900"
      } :
      { for env in module.environment_infrastructure.resolved_contract.api.env : env.name => env.value }[name] == value
    ])
    error_message = "The Dev Merchant API reconciles every 4 hours and listens for billing change hints with a 15-minute idle recheck."
  }
}

run "console_keys_and_persistent_storage_belong_to_licensing_api" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = (
      { for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name => setting.secret_name if startswith(setting.name, "Admin") && setting.secret_name != null
        } == {
        AdminMfa__Keys__dev-v1    = "console-mfa-v1"
        AdminSessions__SigningKey = "console-session-signing"
      } && length(azurerm_container_app.licensing["web"].secret) == 0 &&
      alltrue([
        for name, assignment in azurerm_role_assignment.licensing_console_secret :
        assignment.scope == "${azurerm_key_vault.licensing_console.id}/secrets/${name}" &&
        assignment.principal_id == module.licensing_identities.identities.app.principal_id
      ])
    )
    error_message = "The Licensing API alone must reference and read the two named Console secrets."
  }

  assert {
    condition = (
      one(azurerm_container_app.licensing["api"].template[0].volume).storage_name == azapi_resource.licensing_keys_mount.name &&
      one(azurerm_container_app.licensing["api"].template[0].container[0].volume_mounts).path == local.console_key_ring_directory &&
      length(azurerm_container_app.licensing["web"].template[0].volume) == 0 &&
      azapi_resource.licensing_keys_mount.body.properties.azureFile.identity == "system" &&
      azapi_resource.licensing_key_ring_account.body.properties.allowSharedKeyAccess == false &&
      azurerm_role_assignment.licensing_keys_smb.principal_id == module.environment_infrastructure.environment_principal_id
    )
    error_message = "The Licensing API must mount its persistent key ring through the environment's managed identity."
  }
}

run "licensing_placeholders_share_hosting_but_keep_separate_identities" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = (
      output.licensing.database == "intelibill_licensing_dev" &&
      output.licensing.identities.app.name == "id-licensing-app-dev" &&
      output.licensing.identities.migrator.name == "id-licensing-migrator-dev" &&
      azurerm_container_app.licensing["api"].identity[0].identity_ids == toset([output.licensing.identities.app.id]) &&
      azurerm_container_app_job.licensing_migrate.identity[0].identity_ids == toset([output.licensing.identities.migrator.id])
    )
    error_message = "Licensing must attach its own runtime and migration identities."
  }

  assert {
    condition = (
      { for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name => setting.value if startswith(setting.name, "LicensingDatabase__")
        } == {
        LicensingDatabase__Host         = module.database.fqdn
        LicensingDatabase__Database     = "intelibill_licensing_dev"
        LicensingDatabase__Username     = "id-licensing-app-dev"
        LicensingDatabase__UseEntraAuth = "true"
      } &&
      { for setting in azurerm_container_app_job.licensing_migrate.template[0].container[0].env :
        setting.name => setting.value if startswith(setting.name, "LicensingMigrationDatabase__")
        } == {
        LicensingMigrationDatabase__Host         = module.database.fqdn
        LicensingMigrationDatabase__Database     = "intelibill_licensing_dev"
        LicensingMigrationDatabase__Username     = "id-licensing-migrator-dev"
        LicensingMigrationDatabase__UseEntraAuth = "true"
      }
    )
    error_message = "The API and migration job must each get their own Entra database settings without passwords."
  }

  assert {
    condition = (
      alltrue([
        for app in values(azurerm_container_app.licensing) :
        app.container_app_environment_id == module.environment_infrastructure.environment_id &&
        !app.ingress[0].allow_insecure_connections &&
        app.template[0].max_replicas == 1 &&
        app.template[0].container[0].image == var.bootstrap_image
      ]) &&
      !azurerm_container_app.licensing["api"].ingress[0].external_enabled &&
      azurerm_container_app.licensing["web"].ingress[0].external_enabled &&
      azurerm_container_app_job.licensing_migrate.container_app_environment_id == module.environment_infrastructure.environment_id &&
      length(azurerm_container_app_job.licensing_migrate.manual_trigger_config) == 1
    )
    error_message = "Licensing must use the Dev environment with an internal API, HTTPS Console and manual migrator."
  }

  assert {
    condition = (
      { for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name => setting.value if startswith(setting.name, "AdminConsole__")
        } == {
        AdminConsole__PrivateOrigin = "https://intelibill-dev-licensing-api.internal.${module.environment_infrastructure.environment_default_domain}"
        AdminConsole__PublicOrigin  = "https://intelibill-dev-licensing-web.${module.environment_infrastructure.environment_default_domain}"
      } &&
      { for setting in azurerm_container_app.licensing["web"].template[0].container[0].env :
        setting.name => setting.value if contains(["API_ORIGIN", "ADMIN_PUBLIC_ORIGIN"], setting.name)
        } == {
        API_ORIGIN          = "https://intelibill-dev-licensing-api.internal.${module.environment_infrastructure.environment_default_domain}"
        ADMIN_PUBLIC_ORIGIN = "https://intelibill-dev-licensing-web.${module.environment_infrastructure.environment_default_domain}"
      }
    )
    error_message = "Licensing must send requests to the private API origin and validate the public console origin."
  }

  assert {
    condition = (
      { for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name => setting.value if startswith(setting.name, "CataloguePublication__")
        } == {
        "CataloguePublication__Mode"                         = "Live"
        "CataloguePublication__Revision"                     = "dev-catalogue-v3"
        "CataloguePublication__PriceBasis"                   = "TaxInclusiveFinal"
        "CataloguePublication__AccountingTreatmentReference" = "dev-paid-plan-v1"
      } &&
      length([
        for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name if startswith(setting.name, "CataloguePublication__ApprovedSnapshots__")
      ]) == 0 &&
      alltrue([
        for setting in azurerm_container_app.licensing["web"].template[0].container[0].env :
        !startswith(setting.name, "CataloguePublication__")
      ])
    )
    error_message = "The Dev Licensing API must keep only the four live catalogue publication settings with no pinned snapshot hashes."
  }
}

run "razorpay_checkout_is_test_mode_on_the_dev_licensing_api" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = (
      { for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name => setting.value if startswith(setting.name, "Payments__") && setting.secret_name == null
        } == {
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
      } &&
      !azurerm_container_app.licensing["api"].ingress[0].external_enabled &&
      alltrue([
        for setting in azurerm_container_app.licensing["web"].template[0].container[0].env :
        !startswith(setting.name, "Payments__")
      ])
    )
    error_message = "Razorpay checkout must use Test Mode for full INR payments on the private Dev Licensing API."
  }

  assert {
    condition = (
      { for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
        setting.name => setting.secret_name if startswith(setting.name, "Payments__") && setting.secret_name != null
        } == {
        Payments__Razorpay__KeyId     = "razorpay-test-key-id"
        Payments__Razorpay__KeySecret = "razorpay-test-key-secret"
      } &&
      toset(keys(azurerm_role_assignment.licensing_razorpay_test_secret)) == toset(["razorpay-test-key-id", "razorpay-test-key-secret"]) &&
      alltrue([
        for name, grant in azurerm_role_assignment.licensing_razorpay_test_secret :
        grant.scope == "${azurerm_key_vault.licensing_console.id}/secrets/${name}" &&
        grant.role_definition_name == "Key Vault Secrets User" &&
        grant.principal_id == module.licensing_identities.identities.app.principal_id &&
        one([for secret in azurerm_container_app.licensing["api"].secret : secret.key_vault_secret_id if secret.name == name]) ==
        "${azurerm_key_vault.licensing_console.vault_uri}secrets/${name}" &&
        one([for secret in azurerm_container_app.licensing["api"].secret : secret.identity if secret.name == name]) ==
        module.licensing_identities.identities.app.id
      ])
    )
    error_message = "The API must use versionless Key Vault references and the runtime identity may read only the two named checkout secrets."
  }
}

run "preserves_deployed_images_on_infrastructure_plans" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  override_data {
    target = data.azapi_resource_list.dev_apps
    values = {
      output = {
        apps = [for name, image in {
          api           = "merchant-api:deployed"
          web           = "merchant-web:deployed"
          licensing-api = "licensing-api:deployed"
          licensing-web = "licensing-web:deployed"
          } : {
          name       = "intelibill-dev-${name}"
          latest     = "${name}--1"
          ready      = "${name}--1"
          containers = [{ name = name == "api" || name == "licensing-api" ? "api" : "web", image = image }]
        }]
      }
    }
  }

  assert {
    condition = (
      module.environment_infrastructure.resolved_contract.application_images == {
        api = "merchant-api:deployed"
        web = "merchant-web:deployed"
      } &&
      azurerm_container_app.licensing["api"].template[0].container[0].image == "licensing-api:deployed" &&
      azurerm_container_app.licensing["web"].template[0].container[0].image == "licensing-web:deployed" &&
      azurerm_container_app_job.licensing_migrate.template[0].container[0].image == var.bootstrap_image
    )
    error_message = "Infrastructure must preserve live API and web images while retaining the migration job bootstrap image."
  }
}

run "rejects_an_existing_app_without_its_expected_container" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  override_data {
    target = data.azapi_resource_list.dev_apps
    values = {
      output = {
        apps = [{
          name       = "intelibill-dev-licensing-api"
          latest     = "licensing-api--1"
          ready      = "licensing-api--1"
          containers = [{ name = "unexpected", image = "sidecar:deployed" }]
        }]
      }
    }
  }

  expect_failures = [data.azapi_resource_list.dev_apps]
}

run "rejects_a_pending_azure_revision" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  override_data {
    target = data.azapi_resource_list.dev_apps
    values = {
      output = {
        apps = [{
          name       = "intelibill-dev-licensing-api"
          latest     = "licensing-api--2"
          ready      = "licensing-api--1"
          containers = [{ name = "api", image = "licensing-api:pending" }]
        }]
      }
    }
  }

  expect_failures = [data.azapi_resource_list.dev_apps]
}

run "owns_foundation_and_wires_dev_workloads" {
  command = plan

  variables {
    subscription_id               = "00000000-0000-0000-0000-000000000001"
    new_relic_api_key_secret_name = "new-relic-api-key"
    bootstrap_image               = "ghcr.io/mendhak/http-https-echo@sha256:0fefe04350131d7bb28355e3bf037062643e45f4a8a32f23679529e1b09d8ce4"
  }

  assert {
    condition = (
      data.azurerm_resource_group.main.name == "intellibill-close-ring1" &&
      data.azurerm_user_assigned_identity.deploy.name == "id-gha-deploy-dev" &&
      data.azurerm_role_definition.container_app_deployer.name == "Intelibill Container App Deployer"
    )
    error_message = "Dev must discover its bootstrap resource group and deploy authority."
  }

  assert {
    condition = (
      local.env == "dev" &&
      local.database_name == "intelibill_dev" &&
      var.bootstrap_image == "ghcr.io/mendhak/http-https-echo@sha256:0fefe04350131d7bb28355e3bf037062643e45f4a8a32f23679529e1b09d8ce4"
    )
    error_message = "Dev must retain its explicit database name and immutable bootstrap image."
  }

  assert {
    condition = (
      output.postgres.server_name == "intellibill-close-ring1-pg-hyd" &&
      toset(output.postgres.databases) == toset(["intelibill_dev", "intelibill_licensing_dev"]) &&
      module.environment_infrastructure.resolved_contract.api.env != null
    )
    error_message = "Merchant and Licensing must have separate databases on the Dev PostgreSQL server."
  }

  assert {
    condition = alltrue([
      for setting in [
        "location\\s*=\\s*var\\.postgres_location",
        "postgres_version\\s*=\\s*\"17\"",
        "postgres_sku\\s*=\\s*\"B_Standard_B2s\"",
        "storage_mb\\s*=\\s*32768",
        "storage_tier\\s*=\\s*\"P4\"",
        "backup_retention_days\\s*=\\s*7",
      ] : can(regex("(?m)^\\s*${setting}\\s*$", file("${path.root}/foundation.tf")))
    ])
    error_message = "Dev must pin the approved PostgreSQL 17 B2s profile and use its database-specific region."
  }

  assert {
    condition     = output.container_apps.environment.name == module.environment_infrastructure.environment_name
    error_message = "The root environment output must come from the environment infrastructure module."
  }

  assert {
    condition     = output.container_apps.api.name == module.environment_infrastructure.api_name
    error_message = "The root API output must come from the environment infrastructure module."
  }

  assert {
    condition     = output.container_apps.web.name == module.environment_infrastructure.web_name
    error_message = "The root web output must come from the environment infrastructure module."
  }

  assert {
    condition     = output.container_apps.migration_job.name == module.environment_infrastructure.migration_job_name
    error_message = "The root migration job output must come from the environment infrastructure module."
  }

  assert {
    condition = (
      output.container_apps.environment.name == "intelibill-dev-env" &&
      output.container_apps.api.name == "intelibill-dev-api" &&
      output.container_apps.web.name == "intelibill-dev-web" &&
      output.container_apps.migration_job.name == "intelibill-dev-migrate"
    )
    error_message = "Dev must publish the environment-specific workload resources."
  }

  assert {
    condition     = output.container_apps.outbound_ip_addresses == module.environment_infrastructure.outbound_ip_addresses
    error_message = "The root must publish the module's complete outbound address set."
  }

  assert {
    condition     = output.container_apps.outbound_ip_addresses == toset(["192.0.2.10", "192.0.2.11", "192.0.2.12"])
    error_message = "The root must preserve the API, web, and migration job outbound address union."
  }

  assert {
    condition     = output.container_apps.observability_secret_configured
    error_message = "The optional observability secret name must be forwarded to the environment module."
  }

  assert {
    condition = (
      module.environment_infrastructure.resolved_contract.api.identity_ids == toset([
        "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-intelibill-app-dev",
      ]) &&
      module.environment_infrastructure.resolved_contract.migration_job.identity_ids == toset([
        "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-intelibill-migrator-dev",
      ])
    )
    error_message = "API and migration workloads must retain their distinct existing identity resource IDs."
  }

  assert {
    condition = (
      module.environment_infrastructure.resolved_contract.api.identity_ids != null &&
      length(regexall("(?m)^\\s*app_identity\\s*=\\s*module\\.workload_identities\\.identities\\.app\\s*$", file("${path.root}/main.tf"))) == 1 &&
      length(regexall("(?m)^\\s*migrator_identity\\s*=\\s*module\\.workload_identities\\.identities\\.migrator\\s*$", file("${path.root}/main.tf"))) == 1 &&
      length(regexall("(?m)^\\s*key_vault\\s*=\\s*module\\.key_vault\\s*$", file("${path.root}/main.tf"))) == 1
    )
    error_message = "Identity objects and the Key Vault contract must be passed directly from their existing modules."
  }

  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.api.env :
      setting.name => setting.value
      if contains(["AZURE_CLIENT_ID", "Database__Username"], setting.name)
      } == {
      AZURE_CLIENT_ID    = "00000000-0000-0000-0000-000000000005"
      Database__Username = "id-intelibill-app-dev"
    }
    error_message = "The API must receive the application identity client ID and database username."
  }

  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.migration_job.env :
      setting.name => setting.value
      if contains(["AZURE_CLIENT_ID", "Database__Username"], setting.name)
      } == {
      AZURE_CLIENT_ID    = "00000000-0000-0000-0000-000000000007"
      Database__Username = "id-intelibill-migrator-dev"
    }
    error_message = "The migration job must receive the migrator identity client ID and database username."
  }

  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.api.env :
      setting.name => setting.value
      if startswith(setting.name, "Database__") && setting.name != "Database__Username"
      } == {
      Database__Database     = "intelibill_dev"
      Database__Host         = "intellibill-close-ring1-pg-hyd.postgres.database.azure.com"
      Database__MaxPoolSize  = "12"
      Database__Port         = "5432"
      Database__UseEntraAuth = "true"
    }
    error_message = "The API must receive the complete dev database connection contract."
  }

  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.migration_job.env :
      setting.name => setting.value
      if startswith(setting.name, "Database__") && setting.name != "Database__Username"
      } == {
      Database__Database     = "intelibill_dev"
      Database__Host         = "intellibill-close-ring1-pg-hyd.postgres.database.azure.com"
      Database__MaxPoolSize  = "12"
      Database__Port         = "5432"
      Database__UseEntraAuth = "true"
    }
    error_message = "The migration job must receive the complete dev database connection contract."
  }

  assert {
    condition = (
      {
        for setting in module.environment_infrastructure.resolved_contract.api.env :
        setting.name => setting.value
        if startswith(setting.name, "Jwt__")
        } == {
        Jwt__KeyVaultKeyId                  = "https://kv-intelibill-dev.vault.azure.net/secrets/jwt-signing-key"
        Jwt__ValidationPublicKeys__version1 = "merchant-public-pem"
      }
    )
    error_message = "The API must receive the existing dev Key Vault signing key."
  }

  assert {
    condition = (
      {
        for setting in module.environment_infrastructure.resolved_contract.api.env :
        setting.name => setting.secret_name
        if setting.secret_name != null && !startswith(setting.name, "HsnService__")
        } == {
        Observability__NewRelic__ApiKey = "new-relic-api-key"
      } &&
      {
        for secret in module.environment_infrastructure.resolved_contract.api.secret_references :
        secret.name => {
          identity            = secret.identity
          key_vault_secret_id = secret.key_vault_secret_id
        } if !startswith(secret.name, "hsn-")
        } == {
        new-relic-api-key = {
          identity            = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/intellibill-close-ring1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-intelibill-app-dev"
          key_vault_secret_id = "https://kv-intelibill-dev.vault.azure.net/secrets/new-relic-api-key"
        }
      }
    )
    error_message = "The optional New Relic secret must use the app identity and dev Key Vault URI."
  }

  assert {
    condition = (
      toset(keys(module.environment_infrastructure.resolved_contract.deploy_role_assignments)) == toset(["api", "migrate", "web"]) &&
      alltrue([
        for assignment in values(module.environment_infrastructure.resolved_contract.deploy_role_assignments) :
        assignment.principal_id == "00000000-0000-0000-0000-000000000003" &&
        assignment.role_definition_id == "/subscriptions/00000000-0000-0000-0000-000000000001/providers/Microsoft.Authorization/roleDefinitions/00000000-0000-0000-0000-000000000004"
      ])
    )
    error_message = "All three dev workload RBAC assignments must use the discovered deploy principal and custom role."
  }
}

run "new_relic_dev_settings_are_applied_by_default" {
  command = plan
  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = contains([
      for setting in module.environment_infrastructure.resolved_contract.api.env : setting.secret_name
      if setting.name == "Observability__NewRelic__ApiKey"
    ], "new-relic-api-key")
    error_message = "Dev must attach the New Relic Key Vault secret by default."
  }

  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.api.env :
      setting.name => setting.value
      if contains(["Observability__NewRelic__ServiceName", "Observability__Logging__MinimumLevel"], setting.name)
      } == {
      Observability__NewRelic__ServiceName = "Intelibill.Api.Dev"
      Observability__Logging__MinimumLevel = "Information"
    }
    error_message = "Dev must use the New Relic dashboard service name and emit successful request logs."
  }
}

run "placeholder_mail_delivery_can_be_disabled" {
  command = plan
  variables {
    subscription_id               = "00000000-0000-0000-0000-000000000001"
    new_relic_api_key_secret_name = null
    enable_hsn_finder_secrets     = false
  }
  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.api.env : setting.name => setting.value
      if startswith(setting.name, "Email__")
      } == {
      Email__Enabled      = "false"
      Email__LocalCapture = "false"
      } && length(module.environment_infrastructure.resolved_contract.api.secret_references) == 0 && length([
        for secret in azurerm_container_app.licensing["api"].secret : secret
        if startswith(secret.name, "admin-mail-")
    ]) == 0
    error_message = "The placeholder configuration must omit SMTP references from both APIs."
  }
}

run "mail_delivery_references_reach_both_apis" {
  command = plan
  variables {
    subscription_id               = "00000000-0000-0000-0000-000000000001"
    new_relic_api_key_secret_name = null
    enable_mail_delivery          = true
  }
  assert {
    condition = {
      for setting in module.environment_infrastructure.resolved_contract.api.env : setting.name => coalesce(setting.value, setting.secret_name)
      if startswith(setting.name, "Email__") || setting.name == "Identity__OutboxKey"
      } == {
      Email__Enabled      = "true"
      Email__LocalCapture = "false"
      Email__Host         = "dotplus-smtp-host"
      Email__Port         = "587"
      Email__UseStartTls  = "true"
      Email__Username     = "dotplus-smtp-user"
      Email__FromEmail    = "dotplus-smtp-from"
      Email__FromName     = "Intelibill Dev"
      Email__Password     = "dotplus-smtp-pass"
      Identity__OutboxKey = "identity-outbox-key"
    }
    error_message = "Merchant must keep its live mail settings and outbox reference."
  }
  assert {
    condition = {
      for secret in module.environment_infrastructure.resolved_contract.api.secret_references :
      secret.name => secret.key_vault_secret_id if !startswith(secret.name, "hsn-")
      } == {
      dotplus-smtp-host   = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-host"
      dotplus-smtp-user   = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-username"
      dotplus-smtp-pass   = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-password"
      dotplus-smtp-from   = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-from-email"
      identity-outbox-key = "https://kv-intelibill-dev.vault.azure.net/secrets/identity-mail-aes-key"
      } && alltrue([
        for secret in module.environment_infrastructure.resolved_contract.api.secret_references :
        secret.identity == module.workload_identities.identities.app.id
    ])
    error_message = "Merchant must resolve the existing vault references using its own identity."
  }
  assert {
    condition = {
      for setting in azurerm_container_app.licensing["api"].template[0].container[0].env :
      setting.name => coalesce(setting.value, setting.secret_name) if startswith(setting.name, "AdminMail__")
      } == {
      AdminMail__Host         = "admin-mail-host"
      AdminMail__Username     = "admin-mail-user"
      AdminMail__Password     = "admin-mail-pass"
      AdminMail__FromEmail    = "admin-mail-from"
      AdminMail__Port         = "587"
      AdminMail__UseStartTls  = "true"
      AdminMail__LocalCapture = "false"
      AdminMail__FromName     = "InteliBill Provider Console"
    }
    error_message = "Licensing must retain its SMTP settings and reference aliases."
  }
  assert {
    condition = {
      for secret in azurerm_container_app.licensing["api"].secret : secret.name => secret.key_vault_secret_id
      if startswith(secret.name, "admin-mail-")
      } == {
      admin-mail-host = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-host"
      admin-mail-user = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-username"
      admin-mail-pass = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-password"
      admin-mail-from = "https://kv-intelibill-dev.vault.azure.net/secrets/dotplus-smtp-from-email"
      } && alltrue([
        for secret in azurerm_container_app.licensing["api"].secret :
        secret.identity == module.licensing_identities.identities.app.id && secret.value == null
        if startswith(secret.name, "admin-mail-")
    ])
    error_message = "Licensing must resolve the same SMTP secrets with its own identity and no literal values."
  }
}

run "hsn_finder_is_a_small_internal_app_with_its_own_secrets" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = (
      azurerm_container_app.hsn_finder.name == "intelibill-dev-hsn-finder" &&
      !azurerm_container_app.hsn_finder.ingress[0].external_enabled &&
      azurerm_container_app.hsn_finder.ingress[0].target_port == 8080 &&
      azurerm_container_app.hsn_finder.template[0].min_replicas == 1 &&
      azurerm_container_app.hsn_finder.template[0].max_replicas == 1 &&
      azurerm_container_app.hsn_finder.template[0].container[0].name == "hsn-finder" &&
      azurerm_container_app.hsn_finder.template[0].container[0].cpu == 0.25 &&
      azurerm_container_app.hsn_finder.template[0].container[0].memory == "0.5Gi" &&
      azurerm_container_app.hsn_finder.template[0].container[0].image == var.bootstrap_image &&
      azurerm_container_app.hsn_finder.identity[0].identity_ids == toset([azurerm_user_assigned_identity.hsn_finder.id]) &&
      one([
        for setting in azurerm_container_app.hsn_finder.template[0].container[0].env :
        setting.value if setting.name == "GstLookup__Provider"
      ]) == "IndiaCos"
    )
    error_message = "The HSN finder must be one always-on internal 0.25 vCPU / 0.5 GiB replica on its own identity and default to IndiaCos."
  }

  assert {
    condition = (
      {
        for setting in azurerm_container_app.hsn_finder.template[0].container[0].env :
        setting.name => setting.secret_name if setting.secret_name != null
        } == {
        Ai__Endpoint                = "hsn-ai-endpoint"
        Ai__ApiKey                  = "hsn-ai-api-key"
        Ai__Model                   = "hsn-ai-model"
        ApiKey__Key                 = "hsn-service-api-key"
        GstLookup__IndiaCos__ApiKey = "gst-indiacos-key"
        GstLookup__GstinApi__ApiKey = "gst-gstinapi-key"
      } &&
      {
        for secret in azurerm_container_app.hsn_finder.secret : secret.name => secret.key_vault_secret_id
        } == {
        hsn-ai-endpoint     = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-ai-endpoint"
        hsn-ai-api-key      = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-ai-api-key"
        hsn-ai-model        = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-ai-model"
        gst-indiacos-key    = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-gst-indiacos-api-key"
        gst-gstinapi-key    = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-gst-gstinapi-api-key"
        hsn-service-api-key = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-service-api-key"
      } &&
      length([
        for setting in azurerm_container_app.hsn_finder.template[0].container[0].env : setting
        if startswith(setting.name, "Ai__") && setting.value != null
      ]) == 0 &&
      alltrue([
        for secret in azurerm_container_app.hsn_finder.secret :
        secret.identity == azurerm_user_assigned_identity.hsn_finder.id && secret.value == null && length(secret.name) <= 20
      ])
    )
    error_message = "The HSN finder must read its endpoint, model and keys from the Dev vault with its own identity."
  }

  assert {
    condition = (
      toset([for assignment in azurerm_role_assignment.hsn_finder_secret : assignment.scope]) == toset([
        "${module.key_vault.id}/secrets/hsn-ai-endpoint",
        "${module.key_vault.id}/secrets/hsn-ai-api-key",
        "${module.key_vault.id}/secrets/hsn-ai-model",
        "${module.key_vault.id}/secrets/hsn-gst-indiacos-api-key",
        "${module.key_vault.id}/secrets/hsn-gst-gstinapi-api-key",
        "${module.key_vault.id}/secrets/hsn-service-api-key",
      ]) &&
      alltrue([
        for assignment in azurerm_role_assignment.hsn_finder_secret :
        assignment.principal_id == azurerm_user_assigned_identity.hsn_finder.principal_id &&
        assignment.role_definition_name == "Key Vault Secrets User"
      ]) &&
      azurerm_role_assignment.hsn_finder_deploy.scope == azurerm_container_app.hsn_finder.id &&
      azurerm_role_assignment.hsn_finder_deploy.principal_id == data.azurerm_user_assigned_identity.deploy.principal_id
    )
    error_message = "The HSN identity may read only its named secrets, and the deploy identity may release only this app."
  }

  assert {
    condition = (
      {
        for setting in module.environment_infrastructure.resolved_contract.api.env :
        setting.name => setting.secret_name if startswith(setting.name, "HsnService__") && setting.value == null
        } == {
        HsnService__ApiKey = "hsn-service-api-key"
      } &&
      {
        for setting in module.environment_infrastructure.resolved_contract.api.env :
        setting.name => setting.value if startswith(setting.name, "HsnService__") && setting.secret_name == null
        } == {
        HsnService__BaseUrl = "https://intelibill-dev-hsn-finder.internal.cae-intelibill-dev.centralindia.azurecontainerapps.io"
      } &&
      {
        for secret in module.environment_infrastructure.resolved_contract.api.secret_references :
        secret.name => secret.key_vault_secret_id if startswith(secret.name, "hsn-")
        } == {
        hsn-service-api-key = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-service-api-key"
      } &&
      alltrue([
        for secret in module.environment_infrastructure.resolved_contract.api.secret_references :
        secret.identity == module.workload_identities.identities.app.id if startswith(secret.name, "hsn-")
      ]) &&
      output.hsn_finder.origin == "https://intelibill-dev-hsn-finder.internal.cae-intelibill-dev.centralindia.azurecontainerapps.io"
    )
    error_message = "The Merchant API must wire the HSN internal URL directly and read only the shared key from the Dev vault."
  }
}

run "hsn_finder_direct_endpoint_and_model_drop_non_secret_vault_refs" {
  command = plan

  variables {
    subscription_id     = "00000000-0000-0000-0000-000000000001"
    hsn_ai_endpoint     = "https://api.openai.com/v1"
    hsn_ai_model        = "gpt-5-mini"
    gst_lookup_provider = "GstinApi"
  }

  assert {
    condition = (
      {
        for setting in azurerm_container_app.hsn_finder.template[0].container[0].env :
        setting.name => setting.value if startswith(setting.name, "Ai__") && setting.secret_name == null
        } == {
        Ai__Endpoint = "https://api.openai.com/v1"
        Ai__Model    = "gpt-5-mini"
      } &&
      one([
        for setting in azurerm_container_app.hsn_finder.template[0].container[0].env :
        setting.value if setting.name == "GstLookup__Provider"
      ]) == "GstinApi" &&
      {
        for secret in azurerm_container_app.hsn_finder.secret : secret.name => secret.key_vault_secret_id
        } == {
        hsn-ai-api-key      = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-ai-api-key"
        gst-indiacos-key    = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-gst-indiacos-api-key"
        gst-gstinapi-key    = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-gst-gstinapi-api-key"
        hsn-service-api-key = "https://kv-intelibill-dev.vault.azure.net/secrets/hsn-service-api-key"
      } &&
      toset([for assignment in azurerm_role_assignment.hsn_finder_secret : assignment.scope]) == toset([
        "${module.key_vault.id}/secrets/hsn-ai-api-key",
        "${module.key_vault.id}/secrets/hsn-gst-indiacos-api-key",
        "${module.key_vault.id}/secrets/hsn-gst-gstinapi-api-key",
        "${module.key_vault.id}/secrets/hsn-service-api-key",
      ])
    )
    error_message = "The Finder must select GstinApi and keep its API keys backed by Key Vault with direct AI settings."
  }
}

run "placeholder_hsn_finder_can_skip_secrets" {
  command = plan

  variables {
    subscription_id           = "00000000-0000-0000-0000-000000000001"
    enable_hsn_finder_secrets = false
  }

  assert {
    condition = (
      length(azurerm_container_app.hsn_finder.secret) == 0 &&
      length(azurerm_role_assignment.hsn_finder_secret) == 0 &&
      length([
        for setting in module.environment_infrastructure.resolved_contract.api.env : setting
        if startswith(setting.name, "HsnService__")
      ]) == 0 &&
      length([
        for secret in module.environment_infrastructure.resolved_contract.api.secret_references : secret
        if startswith(secret.name, "hsn-")
      ]) == 0
    )
    error_message = "Placeholder provisioning must not reference HSN secrets that do not exist yet."
  }
}

run "plans_exact_dev_firewall_rules_from_known_inputs" {
  command = plan

  variables {
    subscription_id                      = "00000000-0000-0000-0000-000000000001"
    container_apps_outbound_ips          = ["192.0.2.10", "192.0.2.11"]
    retained_container_apps_outbound_ips = ["192.0.2.12"]
  }

  assert {
    condition = toset(keys(module.container_apps_egress.allowed_ip_rules)) == toset([
      "container-apps-dev-192-0-2-10",
      "container-apps-dev-192-0-2-11",
      "container-apps-dev-192-0-2-12",
    ])
    error_message = "Dev must plan exact firewall rules for new and retained addresses."
  }
}

run "tenant_files_storage_is_private_lifecycle_managed_and_scoped_to_merchant_api" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = (
      azapi_resource.tenant_files_storage.name == "intelibilldevfiles" &&
      azapi_resource.tenant_files_storage.body.sku.name == "Standard_LRS" &&
      azapi_resource.tenant_files_storage.body.kind == "StorageV2" &&
      azapi_resource.tenant_files_storage.body.properties.supportsHttpsTrafficOnly == true &&
      azapi_resource.tenant_files_storage.body.properties.allowBlobPublicAccess == false &&
      azapi_resource.tenant_files_storage.body.properties.allowSharedKeyAccess == false &&
      azapi_resource.tenant_files_storage.body.properties.minimumTlsVersion == "TLS1_2" &&
      azapi_resource.tenant_files_container.name == "tenant-files" &&
      azapi_resource.tenant_files_container.parent_id == "${azapi_resource.tenant_files_storage.id}/blobServices/default" &&
      azapi_resource.tenant_files_container.body.properties.publicAccess == "None"
    )
    error_message = "Tenant files storage must be a private TLS 1.2 Standard_LRS StorageV2 account with shared keys disabled and a private ARM-managed tenant-files container."
  }

  assert {
    condition = (
      azapi_resource.tenant_files_lifecycle.name == "default" &&
      azapi_resource.tenant_files_lifecycle.parent_id == azapi_resource.tenant_files_storage.id &&
      length(azapi_resource.tenant_files_lifecycle.body.properties.policy.rules) == 2 &&
      {
        for rule in azapi_resource.tenant_files_lifecycle.body.properties.policy.rules :
        rule.name => {
          enabled   = rule.enabled
          type      = rule.type
          blobTypes = rule.definition.filters.blobTypes
          prefixes  = rule.definition.filters.prefixMatch
          days      = rule.definition.actions.baseBlob.delete.daysAfterCreationGreaterThan
        }
        } == {
        delete-expired-exports = {
          enabled   = true
          type      = "Lifecycle"
          blobTypes = ["blockBlob"]
          prefixes  = ["tenant-files/exports/"]
          days      = 8
        }
        delete-expired-tally-batches = {
          enabled   = true
          type      = "Lifecycle"
          blobTypes = ["blockBlob"]
          prefixes  = ["tenant-files/tally-batches/"]
          days      = 91
        }
      }
    )
    error_message = "Lifecycle policy must delete exports after 8 days and Tally batches after 91 days, with no auto-delete rule for gstr2b-imports/."
  }

  assert {
    condition = (
      azurerm_role_assignment.tenant_files_blob_contributor.scope == "${azapi_resource.tenant_files_storage.id}/blobServices/default/containers/tenant-files" &&
      azurerm_role_assignment.tenant_files_blob_contributor.role_definition_name == "Storage Blob Data Contributor" &&
      azurerm_role_assignment.tenant_files_blob_contributor.principal_id == module.workload_identities.identities.app.principal_id
    )
    error_message = "Only the Merchant API managed identity may hold container-scoped Storage Blob Data Contributor on tenant-files."
  }

  assert {
    condition = (
      {
        for setting in module.environment_infrastructure.resolved_contract.api.env :
        setting.name => setting.value
        if startswith(setting.name, "FileStorage__") && setting.secret_name == null
        } == {
        FileStorage__Provider                = "AzureBlob"
        FileStorage__BlobServiceUri          = "https://intelibilldevfiles.blob.core.windows.net"
        FileStorage__ContainerName           = "tenant-files"
        FileStorage__ManagedIdentityClientId = module.workload_identities.identities.app.client_id
      } &&
      output.tenant_files_storage == {
        account_name   = "intelibilldevfiles"
        account_id     = azapi_resource.tenant_files_storage.id
        service_uri    = "https://intelibilldevfiles.blob.core.windows.net"
        container_name = "tenant-files"
      } &&
      alltrue([
        for setting in concat(
          azurerm_container_app.licensing["api"].template[0].container[0].env,
          azurerm_container_app.licensing["web"].template[0].container[0].env,
          azurerm_container_app_job.licensing_migrate.template[0].container[0].env,
          azurerm_container_app.hsn_finder.template[0].container[0].env,
        ) : !startswith(setting.name, "FileStorage__")
      ])
    )
    error_message = "Dev must wire FileStorage__* exclusively to the Merchant API and publish the tenant_files_storage output."
  }
}

run "rejects_invalid_tenant_files_storage_account_name" {
  command = plan

  variables {
    subscription_id                   = "00000000-0000-0000-0000-000000000001"
    tenant_files_storage_account_name = "Intelibill-Files"
  }

  expect_failures = [var.tenant_files_storage_account_name]
}

run "audit_storage_is_private_worm_unlocked_and_least_privilege" {
  command = plan

  variables {
    subscription_id = "00000000-0000-0000-0000-000000000001"
  }

  assert {
    condition = !can(regex(
      "(?m)^resource\\s+\"azapi_resource\"\\s+\"audit_container_immutability\"",
      file("${path.root}/audit-storage.tf"),
    ))
    error_message = "The Dev audit retention policy must update Azure's default policy endpoint."
  }

  assert {
    condition = (
      azapi_resource.audit_storage.name == "intelibilldevaudit" &&
      azapi_resource.audit_storage.location == "centralindia" &&
      azapi_resource.audit_storage.body.sku.name == "Standard_LRS" &&
      azapi_resource.audit_storage.body.kind == "StorageV2" &&
      azapi_resource.audit_storage.body.properties.supportsHttpsTrafficOnly == true &&
      azapi_resource.audit_storage.body.properties.allowBlobPublicAccess == false &&
      azapi_resource.audit_storage.body.properties.allowSharedKeyAccess == false &&
      azapi_resource.audit_storage.body.properties.minimumTlsVersion == "TLS1_2" &&
      azapi_resource.audit_storage.body.properties.publicNetworkAccess == "Enabled" &&
      !can(azapi_resource.audit_storage.body.properties.networkAcls) &&
      azapi_resource.audit_container.name == "audit" &&
      azapi_resource.audit_container.parent_id == "${azapi_resource.audit_storage.id}/blobServices/default" &&
      azapi_resource.audit_container.body.properties.publicAccess == "None"
    )
    error_message = "Audit storage must be a centralindia StorageV2 account with TLS 1.2, shared keys and anonymous access off, no IP rules, and a private audit container."
  }

  assert {
    condition = (
      azapi_update_resource.audit_container_immutability.name == "default" &&
      azapi_update_resource.audit_container_immutability.parent_id == azapi_resource.audit_container.id &&
      azapi_update_resource.audit_container_immutability.body.properties.immutabilityPeriodSinceCreationInDays == 1 &&
      azapi_update_resource.audit_container_immutability.body.properties.allowProtectedAppendWrites == true &&
      !can(regex("(?m)^\\s*prevent_destroy\\s*=", file("${path.root}/audit-storage.tf"))) &&
      !can(regex("(?m)^\\s*resource\\s+\"azapi_resource_action\"", file("${path.root}/audit-storage.tf"))) &&
      !can(regex("immutabilityPolicies/[^\\s\"']+/lock", file("${path.root}/audit-storage.tf")))
    )
    error_message = "Dev audit container must configure an unlocked 1-day WORM policy with protected append writes, no lock resource, and no prevent_destroy."
  }

  assert {
    condition = (
      data.azurerm_role_definition.audit_writer.name == "Intelibill Audit Writer" &&
      data.azurerm_role_definition.audit_table_rotator.name == "Intelibill Audit Table Rotator" &&
      azurerm_role_assignment.audit_api_writer.scope == azapi_resource.audit_storage.id &&
      azurerm_role_assignment.audit_api_writer.role_definition_id == data.azurerm_role_definition.audit_writer.id &&
      azurerm_role_assignment.audit_api_writer.principal_id == module.workload_identities.identities.app.principal_id &&
      azurerm_role_assignment.audit_table_rotator.scope == azapi_resource.audit_storage.id &&
      azurerm_role_assignment.audit_table_rotator.role_definition_id == data.azurerm_role_definition.audit_table_rotator.id &&
      azurerm_role_assignment.audit_table_rotator.principal_id == azurerm_user_assigned_identity.audit_rotator.principal_id &&
      !can(regex("role_definition_name\\s*=\\s*\"[^\"]*(Contributor|Storage (Blob|Table) Data|Owner)[^\"]*\"", file("${path.root}/audit-storage.tf"))) &&
      !can(regex("container_app_deployer|data\\.azurerm_user_assigned_identity\\.deploy", file("${path.root}/audit-storage.tf")))
    )
    error_message = "Audit account must use only the two bootstrap custom roles (no built-in Contributor/Storage Data roles) and grant deploy nothing on the rotator job."
  }

  assert {
    condition = (
      toset(regexall("\"Microsoft\\.Storage/[^\"]+\"", file("${path.root}/../../bootstrap/audit-roles.tf"))) == toset([
        "\"Microsoft.Storage/storageAccounts/blobServices/containers/blobs/read\"",
        "\"Microsoft.Storage/storageAccounts/blobServices/containers/blobs/add/action\"",
        "\"Microsoft.Storage/storageAccounts/tableServices/tables/entities/read\"",
        "\"Microsoft.Storage/storageAccounts/tableServices/tables/entities/add/action\"",
        "\"Microsoft.Storage/storageAccounts/tableServices/tables/read\"",
        "\"Microsoft.Storage/storageAccounts/tableServices/tables/write\"",
        "\"Microsoft.Storage/storageAccounts/tableServices/tables/delete\"",
      ]) &&
      !can(regex("\"[^\"]*(blobs|entities)/(delete|write|update/action)[^\"]*\"", file("${path.root}/../../bootstrap/audit-roles.tf"))) &&
      can(regex("resource \"azurerm_role_definition\" \"audit_writer\"[\\s\\S]*?data_actions = \\[", file("${path.root}/../../bootstrap/audit-roles.tf"))) &&
      can(regex("resource \"azurerm_role_definition\" \"audit_table_rotator\"[\\s\\S]*?data_actions\\s*=\\s*\\[\\]", file("${path.root}/../../bootstrap/audit-roles.tf")))
    )
    error_message = "Bootstrap audit_writer role must grant only read and add/action (never delete, write, or update), and audit_table_rotator must manage tables via Actions only."
  }

  assert {
    condition = (
      azurerm_container_app_job.audit_table_rotator.name == "intelibill-dev-audit-rotator" &&
      azurerm_container_app_job.audit_table_rotator.container_app_environment_id == module.environment_infrastructure.environment_id &&
      azurerm_container_app_job.audit_table_rotator.identity[0].type == "UserAssigned" &&
      azurerm_container_app_job.audit_table_rotator.identity[0].identity_ids == toset([azurerm_user_assigned_identity.audit_rotator.id]) &&
      length(azurerm_container_app_job.audit_table_rotator.schedule_trigger_config) == 1 &&
      azurerm_container_app_job.audit_table_rotator.schedule_trigger_config[0].cron_expression == "15 0,12 * * *" &&
      can(regex("^mcr\\.microsoft\\.com/azure-cli@sha256:[0-9a-f]{64}$", azurerm_container_app_job.audit_table_rotator.template[0].container[0].image)) &&
      {
        for setting in azurerm_container_app_job.audit_table_rotator.template[0].container[0].env :
        setting.name => setting.value
        } == {
        AZURE_CLIENT_ID            = azurerm_user_assigned_identity.audit_rotator.client_id
        AUDIT_ACCOUNT              = "intelibilldevaudit"
        AUDIT_TABLE_PREFIX         = "audit"
        AUDIT_TABLE_RETENTION_DAYS = "8"
        AUDIT_TABLE_LEAD_DAYS      = "3"
      } &&
      strcontains(azurerm_container_app_job.audit_table_rotator.template[0].container[0].args[0], "az login --identity --client-id \"$AZURE_CLIENT_ID\" --allow-no-subscriptions") &&
      strcontains(azurerm_container_app_job.audit_table_rotator.template[0].container[0].args[0], "--auth-mode")
    )
    error_message = "Audit table rotator job must run on schedule with a digest-pinned azure-cli image, user-assigned identity sign-in, and login auth mode."
  }

  assert {
    condition = (
      {
        for setting in module.environment_infrastructure.resolved_contract.api.env :
        setting.name => setting.value
        if startswith(setting.name, "Audit__") && setting.secret_name == null
        } == {
        Audit__Provider                = "Azure"
        Audit__BlobServiceUri          = "https://intelibilldevaudit.blob.core.windows.net"
        Audit__TableServiceUri         = "https://intelibilldevaudit.table.core.windows.net"
        Audit__ContainerName           = "audit"
        Audit__TableNamePrefix         = "audit"
        Audit__ShipIntervalMinutes     = "15"
        Audit__ManagedIdentityClientId = module.workload_identities.identities.app.client_id
      } &&
      output.audit_storage == {
        account_name      = "intelibilldevaudit"
        account_id        = azapi_resource.audit_storage.id
        blob_service_uri  = "https://intelibilldevaudit.blob.core.windows.net"
        table_service_uri = "https://intelibilldevaudit.table.core.windows.net"
        container_name    = "audit"
        table_name_prefix = "audit"
        retention_days    = 1
        rotator_job_name  = "intelibill-dev-audit-rotator"
        rotator_identity  = "id-audit-rotator-dev"
      } &&
      alltrue([
        for setting in concat(
          azurerm_container_app.licensing["api"].template[0].container[0].env,
          azurerm_container_app.licensing["web"].template[0].container[0].env,
          azurerm_container_app_job.licensing_migrate.template[0].container[0].env,
          azurerm_container_app.hsn_finder.template[0].container[0].env,
        ) : !startswith(setting.name, "Audit__")
      ])
    )
    error_message = "Dev must wire Audit__* exclusively to the Merchant API and publish the audit_storage output."
  }
}

run "rejects_invalid_audit_storage_account_name" {
  command = plan

  variables {
    subscription_id            = "00000000-0000-0000-0000-000000000001"
    audit_storage_account_name = "Intelibill-Audit"
  }

  expect_failures = [var.audit_storage_account_name]
}

run "rejects_invalid_audit_storage_replication" {
  command = plan

  variables {
    subscription_id           = "00000000-0000-0000-0000-000000000001"
    audit_storage_replication = "Premium_LRS"
  }

  expect_failures = [var.audit_storage_replication]
}

run "rejects_audit_retention_days_below_minimum" {
  command = plan

  variables {
    subscription_id      = "00000000-0000-0000-0000-000000000001"
    audit_retention_days = 0
  }

  expect_failures = [var.audit_retention_days]
}

run "rejects_audit_retention_days_above_maximum" {
  command = plan

  variables {
    subscription_id      = "00000000-0000-0000-0000-000000000001"
    audit_retention_days = 3651
  }

  expect_failures = [var.audit_retention_days]
}
