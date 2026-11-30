using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Bootstrap;
using Intelibill.Licensing.Infrastructure.AdminIdentities.Mfa;
using Intelibill.Licensing.Infrastructure.Data.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed class LicensingDbContext(DbContextOptions<LicensingDbContext> options) : DbContext(options)
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(BillingChangeVersions.Instance);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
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
        modelBuilder.ApplyConfiguration(new NotificationJobConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationEmailDeliveryConfiguration());
        modelBuilder.ApplyConfiguration(new BillingNoticeContactConfiguration());
        modelBuilder.ApplyConfiguration(new BillingNoticeContactEventConfiguration());
        modelBuilder.ApplyConfiguration(new BillingNoticeContactOperationConfiguration());
    }
}
