using Intelibill.Domain.Entities;

namespace Intelibill.Application.Common.Audit;

public sealed class SettingsAuditManifestProvider : IAuditManifestProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditManifestBuilder builder)
    {
        ConfigureShopAndBankAccounts(builder);
        ConfigureTally(builder);
        ConfigureTillSetupAndDiscounts(builder);
        ConfigureGstAndExpiry(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureShopAndBankAccounts(AuditManifestBuilder builder)
    {
        builder.GenericCapture<Shop>(
            entityTypeName: "Shop",
            category: AuditCategory.Settings,
            createdAction: null,
            updatedAction: AuditActions.ShopUpdated,
            shopIdProperty: nameof(Shop.Id),
            idProperty: nameof(Shop.Id),
            fields:
            [
                new(nameof(Shop.Name), AuditFieldName: "ShopName"),
                new(nameof(Shop.Address), IsPersonal: true),
                new(nameof(Shop.ContactPerson), IsPersonal: true),
                new(nameof(Shop.MobileNumber), IsPersonal: true),
                new(nameof(Shop.City)),
                new(nameof(Shop.State)),
                new(nameof(Shop.Pincode)),
                new(nameof(Shop.GstNumber)),
                new(nameof(Shop.LegalName)),
                new(nameof(Shop.StateCode)),
                new(nameof(Shop.BusinessTimeZoneId)),
                new(nameof(Shop.TaxRegime)),
                new(nameof(Shop.InvoiceSeriesCode)),
                new(nameof(Shop.CreditNoteSeriesCode)),
                new(nameof(Shop.EInvoiceStatus)),
                new(nameof(Shop.GstRegistrationDate)),
                new(nameof(Shop.TaxProfileRevision)),
                new(nameof(Shop.TaxProfileActivatedAt)),
                new(nameof(Shop.GstConversionRevision)),
                new(nameof(Shop.OfflineCutoverDrainStartedAt)),
                new(nameof(Shop.SupplierPayableBasis)),
                new(nameof(Shop.SupplierPayableBasisSince)),
                new(nameof(Shop.InventoryCostBasis)),
                new(nameof(Shop.InventoryCostBasisSince)),
            ]);

        builder.GenericCapture<BankAccount>(
            entityTypeName: "BankAccount",
            category: AuditCategory.Settings,
            createdAction: AuditActions.BankAccountCreated,
            updatedAction: AuditActions.BankAccountUpdated,
            deactivatedAction: AuditActions.BankAccountDeactivated,
            deleteAsDeactivated: true,
            fields:
            [
                new(nameof(BankAccount.BankName)),
                new(nameof(BankAccount.AccountNumber), IsPersonal: true),
                new(nameof(BankAccount.AccountType)),
                new(nameof(BankAccount.IfscCode)),
                new(nameof(BankAccount.AccountHolderName), IsPersonal: true),
            ]);
    }

    private static void ConfigureTally(AuditManifestBuilder builder)
    {
        builder.GenericCapture<ShopTallySettings>(
            entityTypeName: "ShopTallySettings",
            category: AuditCategory.Settings,
            createdAction: AuditActions.ShopTallySettingsUpdated,
            updatedAction: AuditActions.ShopTallySettingsUpdated,
            idProperty: nameof(ShopTallySettings.ShopId),
            fields:
            [
                new(nameof(ShopTallySettings.CompanyName)),
                new(nameof(ShopTallySettings.InvoiceMode)),
                new(nameof(ShopTallySettings.WalkInHandling)),
                new(nameof(ShopTallySettings.SalesLedgerMode)),
                new(nameof(ShopTallySettings.DefaultGodownName)),
                new(nameof(ShopTallySettings.VoucherTypesJson)),
            ]);

        builder.GenericCapture<TallyLedgerMapping>(
            entityTypeName: "TallyLedgerMapping",
            category: AuditCategory.Settings,
            createdAction: AuditActions.TallyProfileUpdated,
            updatedAction: AuditActions.TallyProfileUpdated,
            deactivatedAction: AuditActions.TallyProfileUpdated,
            deleteAsDeactivated: true,
            idProperty: nameof(TallyLedgerMapping.Role),
            secondaryIdProperty: nameof(TallyLedgerMapping.Qualifier),
            fields:
            [
                new(nameof(TallyLedgerMapping.Role)),
                new(nameof(TallyLedgerMapping.Qualifier)),
                new(nameof(TallyLedgerMapping.LedgerName)),
                new(nameof(TallyLedgerMapping.ParentGroup)),
            ]);
    }

    private static void ConfigureTillSetupAndDiscounts(AuditManifestBuilder builder)
    {
        builder.GenericCapture<ShopTillSetting>(
            entityTypeName: "ShopTillSetting",
            category: AuditCategory.Settings,
            createdAction: AuditActions.ShopTillSettingUpdated,
            updatedAction: AuditActions.ShopTillSettingUpdated,
            idProperty: nameof(ShopTillSetting.ShopId),
            fields:
            [
                new(nameof(ShopTillSetting.Enabled)),
            ]);

        builder.GenericCapture<ShopSetupPreferences>(
            entityTypeName: "ShopSetupPreferences",
            category: AuditCategory.Settings,
            createdAction: AuditActions.ShopSetupPreferencesUpdated,
            updatedAction: AuditActions.ShopSetupPreferencesUpdated,
            idProperty: nameof(ShopSetupPreferences.ShopId),
            fields:
            [
                new(nameof(ShopSetupPreferences.ShowOnStartup)),
                new(nameof(ShopSetupPreferences.SampleReceiptAcknowledgedAt)),
            ]);

        builder.GenericCapture<DiscountRule>(
            entityTypeName: "DiscountRule",
            category: AuditCategory.Settings,
            createdAction: AuditActions.DiscountRuleCreated,
            updatedAction: AuditActions.DiscountRuleUpdated,
            deactivatedAction: AuditActions.DiscountRuleDeactivated,
            deactivationProperty: nameof(DiscountRule.IsActive),
            fields:
            [
                new(nameof(DiscountRule.RuleType)),
                new(nameof(DiscountRule.Name), AuditFieldName: "RuleName"),
                new(nameof(DiscountRule.Description)),
                new(nameof(DiscountRule.InventoryBatchId)),
                new(nameof(DiscountRule.Percentage)),
                new(nameof(DiscountRule.ThresholdAmount)),
                new(nameof(DiscountRule.StartsAt)),
                new(nameof(DiscountRule.EndsAt)),
                new(nameof(DiscountRule.IsActive)),
                new(nameof(DiscountRule.DisabledReason)),
                new(nameof(DiscountRule.BelowCostConfirmed)),
                new(nameof(DiscountRule.ReplacesRuleId)),
                new(nameof(DiscountRule.ReplacedByRuleId)),
            ]);
    }

    private static void ConfigureGstAndExpiry(AuditManifestBuilder builder)
    {
        builder.NotAudited<ShopGstLookupSnapshot>(
            "Provider registration evidence can contain personal information and stays in its tenant-isolated record.");

        builder.NotAudited<PartyGstLookupSnapshot>(
            "Provider registration evidence can contain personal information and stays in its tenant-isolated record.");

        builder.ExplicitOrDomainEvent<ShopGstFilingProfileRevision>(
            "GstFilingProfile",
            "Append-only filing profile revision audited via ShopGstFilingProfileRevisedDomainEvent.");

        builder.ExplicitOrDomainEvent<ExpiryPolicyRevision>(
            "ExpiryPolicy",
            "Append-only expiry policy revision audited via explicit ExpiryPolicy.Revised staging.");

        builder.NotAudited<ShopExpiryState>(
            "Internal catalog version counter maintained alongside ExpiryPolicyRevision.");
    }
}
