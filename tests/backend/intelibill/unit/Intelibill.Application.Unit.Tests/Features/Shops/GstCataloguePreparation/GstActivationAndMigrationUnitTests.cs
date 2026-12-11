using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Shops.GstApproval;
using Intelibill.Application.Features.Shops.GstCataloguePreparation;
using Intelibill.Application.Features.Shops.OfflineCutover;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.Shops.GstCataloguePreparation;

public sealed class GstActivationAndMigrationUnitTests
{
    [Fact]
    public void RecordSaleIdempotencyHasher_PreservesLegacyHashWhenRevisionAbsentAndVersionsWhenSupplied()
    {
        var session = new SessionClaims(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.NewGuid(),
            1,
            1,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "Cashier");
        var item = new RecordSaleItemCommand(
            "8901",
            "B1",
            "Soap",
            1m,
            50m,
            100m,
            100m,
            0m,
            false,
            Guid.Parse("33333333-3333-3333-3333-333333333333"));
        var legacy = new RecordSaleCommand(session, "key-1", null, null, null, PaymentMethod.Cash, 100m, 0m, [item]);
        var legacyRepeat = new RecordSaleCommand(
            session,
            "key-1",
            null,
            null,
            null,
            PaymentMethod.Cash,
            100m,
            0m,
            [item],
            ExpectedTaxProfileRevision: null);
        var rev1 = legacy with { ExpectedTaxProfileRevision = 1 };
        var rev2 = legacy with { ExpectedTaxProfileRevision = 2 };

        var legacyHash = RecordSaleIdempotencyHasher.ComputeHash(legacy);
        Assert.Equal(legacyHash, RecordSaleIdempotencyHasher.ComputeHash(legacyRepeat));
        Assert.NotEqual(legacyHash, RecordSaleIdempotencyHasher.ComputeHash(rev1));
        Assert.NotEqual(RecordSaleIdempotencyHasher.ComputeHash(rev1), RecordSaleIdempotencyHasher.ComputeHash(rev2));
    }

    [Fact]
    public void OfflineCutoverPolicy_ComputesConservativeEarliestActivationFromLiveOldLeases()
    {
        var shop = Shop.Create("Main", "Addr", "City", "State", "560001", null, null, null);
        var now = new DateTimeOffset(2026, 6, 10, 10, 0, 0, TimeSpan.Zero);
        shop.DeclareTaxProfile("Main", "29", TaxRegime.Unregistered, null, "A", EInvoiceStatus.NotAttested, Guid.NewGuid(), now);

        var oldSeller = new InvoiceSellerProfile(
            new InvoiceSeller("Main", "Main", "Addr", "29", "Karnataka", null, TaxRegime.Unregistered),
            EInvoiceStatus.NotAttested,
            "A");
        var lease1 = InvoiceLease.Create(
            shop.Id,
            Guid.NewGuid(),
            "d1",
            2026,
            "A/2627/",
            1,
            200,
            6,
            now.AddDays(-2),
            now.AddDays(3),
            sellerProfile: oldSeller);
        var lease2 = InvoiceLease.Create(
            shop.Id,
            Guid.NewGuid(),
            "d2",
            2026,
            "A/2627/",
            201,
            400,
            6,
            now.AddDays(-1),
            now.AddDays(5),
            sellerProfile: oldSeller);

        var status = OfflineCutoverPolicy.EvaluateStatus(shop, [lease1, lease2], now);
        Assert.False(status.CanActivate);
        Assert.Equal(now.AddDays(5), status.EarliestActivationAt);
        Assert.Equal(2, status.ActiveOldLeaseCount);

        var afterExpiry = OfflineCutoverPolicy.EvaluateStatus(shop, [lease1, lease2], now.AddDays(5));
        Assert.True(afterExpiry.CanActivate);
        Assert.Null(afterExpiry.EarliestActivationAt);
    }

    [Fact]
    public void SalesGstPricePolicyCalculator_KeepsSellingPriceInclusiveByDefaultAndAddsGstWhenExplicit()
    {
        var keep = SalesGstPricePolicyCalculator.Resolve(100m, 18m, GstCataloguePricePolicy.KeepSellingPrice);
        Assert.Equal((100m, true, 100m), (keep.SalesPrice, keep.TaxIncluded, keep.CustomerFinalPrice));

        var add = SalesGstPricePolicyCalculator.Resolve(100m, 18m, GstCataloguePricePolicy.AddGstToSellingPrice);
        Assert.Equal((100m, false, 118m), (add.SalesPrice, add.TaxIncluded, add.CustomerFinalPrice));

        var zero = SalesGstPricePolicyCalculator.Resolve(100m, 0m, GstCataloguePricePolicy.KeepSellingPrice);
        Assert.Equal((100m, false, 100m), (zero.SalesPrice, zero.TaxIncluded, zero.CustomerFinalPrice));
    }

    [Fact]
    public void GstCatalogueEvidenceEvaluator_ClassifiesSavedSupplierFinderZeroRateServiceAndFailureCases()
    {
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 6, 10, 10, 0, 0, TimeSpan.Zero);
        var target = new GstCatalogueTargetProfile(TaxRegime.Regular, "29AAPFU0939F1ZR", "29", new DateOnly(2026, 6, 10), 4, 2);

        // Saved valid HSN + rate -> ReadyToApply
        var savedItem = Item.Create(shopId, "Widget", null, "pcs", "BC1", true, userId, "8471", 18m, false, null, GstSupplyClass.Taxable);
        var savedRes = GstCatalogueEvidenceEvaluator.EvaluateItem(savedItem, [], new([], null, null, false), target, now);
        Assert.Equal(GstCatalogueScanRowStatus.ReadyToApply, savedRes.Status);
        Assert.Equal("SavedCatalogue", savedRes.EvidenceSource);

        // Supplier bill consistent HSN + rate -> ReadyToApply
        var noHsnItem = Item.Create(shopId, "Bolt", null, "pcs", "BC2", true, userId, null, 0m, false, null, GstSupplyClass.Taxable);
        var supplierEvidence = new[] { new SupplierBillItemTaxEvidence(noHsnItem.Id, "7318", 18m, new DateOnly(2026, 6, 1)) };
        var supplierRes = GstCatalogueEvidenceEvaluator.EvaluateItem(noHsnItem, [], new(
                supplierEvidence,
                null,
                null,
                false), target, now);
        Assert.Equal(GstCatalogueScanRowStatus.ReadyToApply, supplierRes.Status);
        Assert.Equal("SupplierBill", supplierRes.EvidenceSource);

        // Finder single AI suggestion -> NeedsReview (UnverifiedSuggestion)
        var finderRes = GstCatalogueEvidenceEvaluator.EvaluateItem(
            noHsnItem,
            [],
            new([], null, [new ExternalHsnSuggestion("7318", "18%")], false),
            target,
            now);
        Assert.Equal(GstCatalogueScanRowStatus.NeedsReview, finderRes.Status);
        Assert.Equal(GstCatalogueEvidenceEvaluator.ReasonUnverifiedSuggestion, finderRes.ReviewReasonCode);

        // Finder ambiguous 0% -> NeedsReview (AmbiguousZeroRate)
        var zeroRes = GstCatalogueEvidenceEvaluator.EvaluateItem(
            noHsnItem,
            [],
            new([], null, [new ExternalHsnSuggestion("1006", "0%")], false),
            target,
            now);
        Assert.Equal(GstCatalogueScanRowStatus.NeedsReview, zeroRes.Status);
        Assert.Equal(GstCatalogueEvidenceEvaluator.ReasonAmbiguousZeroRate, zeroRes.ReviewReasonCode);

        // Provider failure -> FailedLookup
        var failRes = GstCatalogueEvidenceEvaluator.EvaluateItem(noHsnItem, [], new([], null, null, true), target, now);
        Assert.Equal(GstCatalogueScanRowStatus.FailedLookup, failRes.Status);

        // Service without SAC -> NeedsReview (ServiceSacRequired)
        var svc = Service.Create(shopId, "SVC-1", "Repair", null, 500m, null, 18m, false, true, userId, GstSupplyClass.Taxable);
        var svcRes = GstCatalogueEvidenceEvaluator.EvaluateService(svc, target, now);
        Assert.Equal(GstCatalogueScanRowStatus.NeedsReview, svcRes.Status);
        Assert.Equal(GstCatalogueEvidenceEvaluator.ReasonServiceSacRequired, svcRes.ReviewReasonCode);
    }
}
