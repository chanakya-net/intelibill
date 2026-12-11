using Intelibill.Domain.Entities;

namespace Intelibill.Application.Common.Audit;

public sealed class MasterDataAuditManifestProvider : IAuditManifestProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditManifestBuilder builder)
    {
        ConfigureCatalogue(builder);
        ConfigureParties(builder);
        ConfigureExpenseCategoriesAndTills(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureCatalogue(AuditManifestBuilder builder)
    {
        builder.GenericCapture<Item>(
            entityTypeName: "Item",
            category: AuditCategory.Change,
            createdAction: AuditActions.ItemCreated,
            updatedAction: AuditActions.ItemUpdated,
            deactivatedAction: AuditActions.ItemDeactivated,
            deactivationProperty: nameof(Item.IsActive),
            fields:
            [
                new(nameof(Item.Name), AuditFieldName: "ItemName"),
                new(nameof(Item.Description)),
                new(nameof(Item.Uom)),
                new(nameof(Item.UnitCode)),
                new(nameof(Item.QuantityScale)),
                new(nameof(Item.Barcode)),
                new(nameof(Item.IsActive)),
                new(nameof(Item.HsnCode)),
                new(nameof(Item.DefaultTaxRatePercent)),
                new(nameof(Item.DefaultTaxIncluded)),
                new(nameof(Item.SupplyClass)),
                new(nameof(Item.SalesGstApprovedRevision)),
            ]);

        builder.GenericCapture<Service>(
            entityTypeName: "Service",
            category: AuditCategory.Change,
            createdAction: AuditActions.ServiceCreated,
            updatedAction: AuditActions.ServiceUpdated,
            deactivatedAction: AuditActions.ServiceDeactivated,
            deactivationProperty: nameof(Service.IsActive),
            fields:
            [
                new(nameof(Service.Code), AuditFieldName: "ServiceCode"),
                new(nameof(Service.Name), AuditFieldName: "ServiceName"),
                new(nameof(Service.Description)),
                new(nameof(Service.Price)),
                new(nameof(Service.HsnCode)),
                new(nameof(Service.TaxRatePercent)),
                new(nameof(Service.TaxIncluded)),
                new(nameof(Service.SupplyClass)),
                new(nameof(Service.SalesGstApprovedRevision)),
                new(nameof(Service.IsActive)),
            ]);
    }

    private static void ConfigureParties(AuditManifestBuilder builder)
    {
        builder.GenericCapture<Customer>(
            entityTypeName: "Customer",
            category: AuditCategory.Change,
            createdAction: AuditActions.CustomerCreated,
            updatedAction: AuditActions.CustomerUpdated,
            deactivatedAction: AuditActions.CustomerDeactivated,
            deactivationProperty: nameof(Customer.IsActive),
            fields:
            [
                new(nameof(Customer.Name), IsPersonal: true),
                new(nameof(Customer.PhoneNumber), IsPersonal: true),
                new(nameof(Customer.Address), IsPersonal: true),
                new(nameof(Customer.Gstin), IsPersonal: true),
                new(nameof(Customer.Uin), IsPersonal: true),
                new(nameof(Customer.CreditLimit)),
                new(nameof(Customer.CreditPolicyMode)),
                new(nameof(Customer.CreditTermsDays)),
                new(nameof(Customer.StateCode)),
                new(nameof(Customer.RegistrationType)),
                new(nameof(Customer.IsActive)),
            ]);

        builder.GenericCapture<Supplier>(
            entityTypeName: "Supplier",
            category: AuditCategory.Change,
            createdAction: AuditActions.SupplierCreated,
            updatedAction: AuditActions.SupplierUpdated,
            deactivatedAction: AuditActions.SupplierDeactivated,
            deactivationProperty: nameof(Supplier.IsActive),
            fields:
            [
                new(nameof(Supplier.Name), IsPersonal: true),
                new(nameof(Supplier.ContactPersonName), IsPersonal: true),
                new(nameof(Supplier.ContactPersonPhone), IsPersonal: true),
                new(nameof(Supplier.Address), IsPersonal: true),
                new(nameof(Supplier.Pan), IsPersonal: true),
                new(nameof(Supplier.LegalName), IsPersonal: true),
                new(nameof(Supplier.Pin), AuditFieldName: "PostalPin", IsPersonal: true),
                new(nameof(Supplier.City)),
                new(nameof(Supplier.RegistrationType)),
                new(nameof(Supplier.Gstin)),
                new(nameof(Supplier.StateCode)),
                new(nameof(Supplier.IsActive)),
                new(nameof(Supplier.IsPreferred)),
            ]);
    }

    private static void ConfigureExpenseCategoriesAndTills(AuditManifestBuilder builder)
    {
        builder.GenericCapture<ExpenseCategory>(
            entityTypeName: "ExpenseCategory",
            category: AuditCategory.Change,
            createdAction: AuditActions.ExpenseCategoryCreated,
            updatedAction: AuditActions.ExpenseCategoryUpdated,
            deactivatedAction: AuditActions.ExpenseCategoryDeactivated,
            deleteAsDeactivated: true,
            fields:
            [
                new(nameof(ExpenseCategory.Name), AuditFieldName: "CategoryName"),
            ]);

        builder.GenericCapture<Till>(
            entityTypeName: "Till",
            category: AuditCategory.Change,
            createdAction: AuditActions.TillCreated,
            updatedAction: AuditActions.TillUpdated,
            fields:
            [
                new(nameof(Till.Name), AuditFieldName: "TillName"),
            ]);
    }
}
