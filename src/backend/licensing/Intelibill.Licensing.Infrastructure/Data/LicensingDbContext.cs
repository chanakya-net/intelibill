using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Bootstrap;
using Intelibill.Licensing.Infrastructure.AdminIdentities.Mfa;
using Intelibill.Licensing.Infrastructure.Data.Configurations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext(DbContextOptions<LicensingDbContext> options) : DbContext(options)
{
    private readonly NpgsqlDataSource? ownedDataSource;

    // Design-time callers own a separate pool. The API's singleton pool is owned by DI.
    internal LicensingDbContext(DbContextOptions<LicensingDbContext> options, NpgsqlDataSource dataSource)
        : this(options) => ownedDataSource = dataSource;

    public override void Dispose()
    {
        try
        {
            base.Dispose();
        }
        finally
        {
            ownedDataSource?.Dispose();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            if (ownedDataSource is not null)
            {
                await ownedDataSource.DisposeAsync();
            }
        }
    }

#pragma warning disable CA1062 // An explicit null guard on optionsBuilder would change exception behavior.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(
            BillingChangeVersions.Instance,
            Intelibill.Shared.Web.Persistence.RowLockCommandInterceptor.Instance);
#pragma warning restore CA1062

    private static void ConfigureAdmin(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new BootstrapMapping());
        modelBuilder.ApplyConfiguration(new AdminIdentityMapping());
        modelBuilder.ApplyConfiguration(new EnrollmentCredentialMapping());
        modelBuilder.ApplyConfiguration(new ProviderAuditMapping());
        modelBuilder.ApplyConfiguration(new BootstrapRateBucketMapping());
        modelBuilder.ApplyConfiguration(new AdminInvitationMapping());
        modelBuilder.ApplyConfiguration(new AdminSessionMapping());
        modelBuilder.ApplyConfiguration(new AdminRefreshCredentialMapping());
        modelBuilder.ApplyConfiguration(new AdminSignInBucketMapping());
        modelBuilder.ApplyConfiguration(new AdminTotpMapping());
        modelBuilder.ApplyConfiguration(new AdminRecoveryCodeMapping());
        modelBuilder.ApplyConfiguration(new AdminRecoveryMapping());
    }

    private static void ConfigureBillingAndCatalogue(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new MerchantBillingDelegationUseConfiguration());
        modelBuilder.ApplyConfiguration(new BillingAccountConfiguration());
        modelBuilder.ApplyConfiguration(new BillingAccountMemberConfiguration());
        modelBuilder.ApplyConfiguration(new PlanConfiguration());
        modelBuilder.ApplyConfiguration(new PlanVersionConfiguration());
        modelBuilder.ApplyConfiguration(new TrialPolicyVersionConfiguration());
        modelBuilder.ApplyConfiguration(new CatalogueDraftChangeConfiguration());
        modelBuilder.ApplyConfiguration(new CataloguePreparationConfiguration());
        modelBuilder.ApplyConfiguration(new CataloguePublicationConfiguration());
        modelBuilder.ApplyConfiguration(new PublishedCatalogueOfferConfiguration());
        modelBuilder.ApplyConfiguration(new CatalogueRetirementConfiguration());
        modelBuilder.ApplyConfiguration(new WithdrawnCatalogueOfferConfiguration());
    }

#pragma warning disable CA1062 // An explicit null guard on modelBuilder would change exception behavior.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ConfigurePostgresJsonFunctions();
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(LicensingDbContext).Assembly,
                type =>
                    type.Namespace is "Intelibill.Licensing.Infrastructure.Data.Records"
                        or "Intelibill.Licensing.Infrastructure.Data.Functions"
                        or "Intelibill.Licensing.Infrastructure.Data.Views");
        ConfigureAdmin(modelBuilder);
        ConfigureBillingAndCatalogue(modelBuilder);
        modelBuilder.ApplyConfiguration(new NotificationJobConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationEmailDeliveryConfiguration());
        modelBuilder.ApplyConfiguration(new BillingNoticeContactConfiguration());
        modelBuilder.ApplyConfiguration(new BillingNoticeContactEventConfiguration());
        modelBuilder.ApplyConfiguration(new BillingNoticeContactOperationConfiguration());
    }
#pragma warning restore CA1062
}
