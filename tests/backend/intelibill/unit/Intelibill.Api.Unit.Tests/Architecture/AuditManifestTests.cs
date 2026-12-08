using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Audit;
using Intelibill.Shared.Web.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Architecture;

public sealed class AuditManifestTests
{
    [Fact]
    public void EveryEfMappedEntity_IsExplicitlyClassifiedInAuditManifest()
    {
        var manifest = BuildRegisteredManifest();
        using var context = CreateModelContext();

        var mappedTypes = context.Model.GetEntityTypes()
            .Where(entity => !entity.IsOwned())
            .Select(entity => entity.ClrType)
            .ToHashSet();

        var classifiedTypes = manifest.Policies
            .Select(policy => policy.EntityType)
            .ToHashSet();

        var unclassified = mappedTypes.Except(classifiedTypes)
            .Select(type => type.FullName!)
            .Order(StringComparer.Ordinal)
            .ToList();
        var stale = classifiedTypes.Except(mappedTypes)
            .Select(type => type.FullName!)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(
            unclassified.Count == 0,
            "Unclassified EF entity types missing from AuditManifest:\n" + string.Join("\n", unclassified));
        Assert.True(
            stale.Count == 0,
            "Stale entity types in AuditManifest not present in ApplicationDbContext:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void EveryNotAuditedAndExplicitEntity_HasNonEmptyReason()
    {
        var manifest = BuildRegisteredManifest();

        var missingReasons = manifest.Policies
            .Where(policy => policy.CaptureMode != AuditEntityCaptureMode.GenericChangeCapture)
            .Where(policy => string.IsNullOrWhiteSpace(policy.Reason))
            .Select(policy => policy.EntityType.FullName!)
            .ToList();

        Assert.Empty(missingReasons);
    }

    [Fact]
    public void EveryAllowlistedFieldInManifest_ExistsOnEfEntityAndIsNeverACredentialName()
    {
        var manifest = BuildRegisteredManifest();
        using var context = CreateModelContext();

        var credentialOffenders = new List<string>();
        var missingPropertyOffenders = new List<string>();

        foreach (var policy in manifest.Policies.Where(p => p.CaptureMode == AuditEntityCaptureMode.GenericChangeCapture))
        {
            var efEntity = context.Model.FindEntityType(policy.EntityType);
            Assert.NotNull(efEntity);

            CheckEfProperty(efEntity, policy.EntityTypeName, policy.ShopIdProperty, missingPropertyOffenders);
            CheckEfProperty(efEntity, policy.EntityTypeName, policy.IdProperty, missingPropertyOffenders);
            if (!string.IsNullOrWhiteSpace(policy.SecondaryIdProperty))
            {
                CheckEfProperty(efEntity, policy.EntityTypeName, policy.SecondaryIdProperty, missingPropertyOffenders);
            }

            if (!string.IsNullOrWhiteSpace(policy.DeactivationProperty))
            {
                CheckEfProperty(efEntity, policy.EntityTypeName, policy.DeactivationProperty, missingPropertyOffenders);
            }

            foreach (var field in policy.Fields)
            {
                CheckEfProperty(efEntity, policy.EntityTypeName, field.PropertyName, missingPropertyOffenders);

                if (LogEventRedactor.IsCredentialName(field.EffectiveFieldName)
                    || AuditFieldRedaction.IsCredentialName(field.EffectiveFieldName))
                {
                    credentialOffenders.Add($"{policy.EntityTypeName}.{field.EffectiveFieldName}");
                }
            }
        }

        Assert.True(
            missingPropertyOffenders.Count == 0,
            "AuditManifest references unknown EF properties:\n" + string.Join("\n", missingPropertyOffenders));
        Assert.True(
            credentialOffenders.Count == 0,
            "AuditManifest allowlists fields matching LogEventRedactor.IsCredentialName:\n"
            + string.Join("\n", credentialOffenders));
    }

    [Fact]
    public void PersonalFieldsAndCommercialNames_FollowChange6Classification()
    {
        var manifest = BuildRegisteredManifest();

        Assert.True(manifest.TryGetPolicy(typeof(BankAccount), out var bankPolicy));
        var accountNumber = Assert.Single(bankPolicy.Fields, f => f.PropertyName == nameof(BankAccount.AccountNumber));
        Assert.True(accountNumber.IsPersonal);

        Assert.True(manifest.TryGetPolicy(typeof(Customer), out var customerPolicy));
        Assert.True(customerPolicy.Fields.Single(f => f.PropertyName == nameof(Customer.PhoneNumber)).IsPersonal);
        Assert.True(customerPolicy.Fields.Single(f => f.PropertyName == nameof(Customer.Name)).IsPersonal);
        Assert.False(customerPolicy.Fields.Single(f => f.PropertyName == nameof(Customer.CreditLimit)).IsPersonal);

        Assert.True(manifest.TryGetPolicy(typeof(Supplier), out var supplierPolicy));
        Assert.True(supplierPolicy.Fields.Single(f => f.PropertyName == nameof(Supplier.Pan)).IsPersonal);

        // Commercial names must use non-personal audit field names so values are not masked by AuditEventWriter.
        var classifier = new LogEventRedactorFieldClassifier();
        foreach (var type in new[] { typeof(Item), typeof(Service), typeof(Till), typeof(ExpenseCategory), typeof(DiscountRule) })
        {
            Assert.True(manifest.TryGetPolicy(type, out var policy));
            var nameField = Assert.Single(policy.Fields, f => f.PropertyName == "Name");
            Assert.False(nameField.IsPersonal);
            Assert.False(classifier.IsPersonalFieldName(nameField.EffectiveFieldName));
        }
    }

    [Theory]
    [InlineData("Authorization")]
    [InlineData("PasswordHash")]
    [InlineData("AccessToken")]
    [InlineData("RefreshToken")]
    [InlineData("ApiKey")]
    [InlineData("ClientSecret")]
    [InlineData("ConnectionString")]
    [InlineData("ResetLink")]
    [InlineData("OtpCode")]
    [InlineData("Code")]
    [InlineData("Pin")]
    [InlineData("Signature")]
    [InlineData("StatusCode")]
    [InlineData("ServiceCode")]
    [InlineData("SalesPrice")]
    [InlineData("CreditLimit")]
    [InlineData("HsnCode")]
    public void AuditFieldRedaction_MatchesLogEventRedactorCredentialRules(string fieldName)
    {
        var expected = LogEventRedactor.IsCredentialName(fieldName);
        Assert.Equal(expected, AuditFieldRedaction.IsCredentialName(fieldName));
        Assert.Equal(expected, new LogEventRedactorFieldClassifier().IsCredentialName(fieldName));
    }

    [Fact]
    public void AuditEventWriter_WithLogEventRedactorClassifier_DropsCredentialAndCountsMetricWithoutThrowing()
    {
        var dropReporter = Substitute.For<IAuditFieldDropReporter>();
        var classifier = new LogEventRedactorFieldClassifier();
        var writer = new AuditEventWriter(dropReporter, classifier);
        var context = Substitute.For<IAuditContext>();
        context.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, Guid.NewGuid(), "Owner", null));

        var staged = new StagedAuditEvent(
            Guid.NewGuid(),
            AuditActions.ItemUpdated,
            AuditCategory.Change,
            new AuditEntityRef("Item", "item-1"),
            Changes:
            [
                new AuditFieldChange("Password", "old", "new"),
                new AuditFieldChange("ResetLink", "https://a", "https://b"),
                new AuditFieldChange("ItemName", "Old Rice", "New Rice"),
            ]);

        var serialized = writer.Write(staged, context, DateTimeOffset.UtcNow);

        Assert.Equal(2, serialized.DroppedFieldCount);
        dropReporter.Received(1).RecordFieldsDropped(2);

        using var doc = JsonDocument.Parse(serialized.PayloadJson);
        var change = Assert.Single(doc.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal("ItemName", change.GetProperty("field").GetString());
        Assert.Equal("Old Rice", change.GetProperty("from").GetString());
        Assert.Equal("New Rice", change.GetProperty("to").GetString());
    }

    private static AuditManifest BuildRegisteredManifest()
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<AuditManifest>();
    }

    private static ApplicationDbContext CreateModelContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-manifest-{Guid.NewGuid():N}")
            .Options;
        return new ApplicationDbContext(options);
    }

    private static void CheckEfProperty(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType efEntity,
        string entityName,
        string propertyName,
        List<string> offenders)
    {
        if (efEntity.FindProperty(propertyName) is null)
        {
            offenders.Add($"{entityName}.{propertyName}");
        }
    }
}
