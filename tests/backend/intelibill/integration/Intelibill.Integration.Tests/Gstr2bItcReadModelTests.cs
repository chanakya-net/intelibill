using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class Gstr2bItcReadModelTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ClaimEvidence_UsesAvailablePortalLinesAndEligibleBookTax()
    {
        using var shop = await OpenShopAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var sut = scope.ServiceProvider.GetRequiredService<IGstr2bItcReadModel>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var key = new Gstr2bPeriodKey(shop.ShopId, TestTaxProfile.NewGstin(), new GstReturnMonth(202610));
        var supplier = AddSupplier(db, shop.ShopId);
        var october = new DateOnly(2026, 10, 8);
        var ordinary = AddBill(db, key, supplier, "INV-1", october, ItcEligibility.Eligible);
        var reverseCharge = AddBill(db, key, supplier, "INV-2", october, ItcEligibility.Eligible, reverseCharge: true);
        var temporary = AddBill(db, key, supplier, "INV-3", october, ItcEligibility.Eligible);
        var blocked = AddBill(db, key, supplier, "INV-4", october, ItcEligibility.Ineligible17_5);
        var unconfirmed = AddBill(db, key, supplier, "INV-5", october, ItcEligibility.Eligible);
        var mismatch = AddBill(db, key, supplier, "INV-6", october, ItcEligibility.Eligible);
        var suppressed = AddBill(db, key, supplier, "INV-7", october, ItcEligibility.Eligible);
        var ineligible = Gstr2bMatchCase.Open(key, "old-case-key", Gstr2bMatchOutcome.OnlyInBooks,
            null, suppressed.Id, suppressed.SupplierGstin, Guid.NewGuid(), Now);
        var resolution = ineligible.MarkIneligible(
            Gstr2bIneligibilityReason.DuplicateClaim, "Already claimed", ineligible.OpenedBy, Now);
        Assert.False(resolution.IsError);
        ineligible.SetCurrent(false);
        repository.AddCase(ineligible);

        var import = await AddMatchesAsync(repository, key, [
            new(ordinary, Gstr2bItcAvailability.Available),
            new(ordinary, Gstr2bItcAvailability.Rejected, IsReportable: false),
            new(reverseCharge, Gstr2bItcAvailability.Available),
            new(temporary, Gstr2bItcAvailability.Temporary),
            new(blocked, Gstr2bItcAvailability.Available),
            new(unconfirmed, Gstr2bItcAvailability.Available, Outcome: Gstr2bMatchOutcome.MatchedWithDifference),
            new(mismatch, Gstr2bItcAvailability.Available, SupplierGstin: TestTaxProfile.NewGstin()),
            new(suppressed, Gstr2bItcAvailability.Available),
        ]);
        await db.SaveChangesAsync();

        var claims = await sut.ListClaimsAsync(key, TestContext.Current.CancellationToken);
        var ordinaryClaim = Assert.Single(claims, claim => claim.IsOrdinaryClaim);
        Assert.Equal(ordinary.Id, ordinaryClaim.SupplierBillId);
        Assert.Equal(new Gstr2bAmounts(100m, 0m, 9m, 9m, 0m), ordinaryClaim.EligibleBookAmounts);
        Assert.Equal(reverseCharge.Id, Assert.Single(claims, claim => claim.ReverseCharge).SupplierBillId);

        var totals = await sut.GetAutoPopulatedTotalsAsync(key, TestContext.Current.CancellationToken);
        Assert.Equal(4, totals.Buckets.Count);
        Assert.Equal(1, Assert.Single(totals.Buckets, bucket => bucket.Availability == Gstr2bItcAvailability.Temporary).DocumentCount);
        var supplierGstin = Assert.IsType<string>(supplier.Gstin);
        var matchKey = Gstr2bDocumentKey.Create(supplierGstin, Gstr2bDocumentKind.Invoice, "INV-1", october).ToString();
        var choices = await repository.ListLinesByMatchKeyAsync(key, import.Id, matchKey, 10, TestContext.Current.CancellationToken);
        Assert.Equal(Gstr2bItcAvailability.Available, Assert.Single(choices).ItcAvailability);
        var status = await sut.GetStatusAsync(key, TestContext.Current.CancellationToken);
        Assert.True(status.Imported);
        Assert.Equal(1, status.ImportVersion);
    }

    [Fact]
    public async Task CandidateBooks_KeepOlderUnclaimedAndOmitPriorQuarterClaimsAndOtherRegistrations()
    {
        using var shop = await OpenShopAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var september = new Gstr2bPeriodKey(shop.ShopId, TestTaxProfile.NewGstin(), new GstReturnMonth(202609));
        var october = september with { ReturnPeriod = new GstReturnMonth(202610) };
        var otherRegistration = october with { RecipientGstin = TestTaxProfile.NewGstin() };
        var supplier = AddSupplier(db, shop.ShopId);
        var claimed = AddBill(db, september, supplier, "INV-1", new DateOnly(2026, 9, 8), ItcEligibility.Eligible);
        var deferred = AddBill(db, september, supplier, "INV-2", new DateOnly(2026, 9, 9), ItcEligibility.Eligible);
        var future = AddBill(db, october, supplier, "INV-3", new DateOnly(2026, 11, 1), ItcEligibility.Eligible);
        var foreign = AddBill(db, otherRegistration, supplier, "INV-4", new DateOnly(2026, 10, 2), ItcEligibility.Eligible);
        var quarter = GstReturnPeriod.Open(shop.ShopId, september.RecipientGstin, GstReturnType.Gstr3b,
            GstPeriodKind.Quarter, new DateOnly(2026, 7, 1));
        var prepared = quarter.Prepare(new GstReturnFigures("{}", new string('a', 64)), Guid.NewGuid(), Now,
            DateOnly.FromDateTime(Now.UtcDateTime));
        Assert.False(prepared.IsError);
        db.GstReturnPeriods.Add(quarter);

        await AddMatchesAsync(sut, september, [new(claimed, Gstr2bItcAvailability.Available)]);
        await AddMatchesAsync(sut, october, [new(claimed, Gstr2bItcAvailability.Available)]);
        await db.SaveChangesAsync();
        var ct = TestContext.Current.CancellationToken;

        var allowed = await sut.ListBookCandidatesAsync(october, 100, ct);
        Assert.Equal(deferred.Id, Assert.Single(allowed).SupplierBillId);
        Assert.Null(await sut.GetBookAsync(october, future.Id, ct));
        Assert.Null(await sut.GetBookAsync(october, foreign.Id, ct));
        var claimModel = scope.ServiceProvider.GetRequiredService<IGstr2bItcReadModel>();
        Assert.Empty(await claimModel.ListClaimsAsync(october, ct));
        Assert.False((await claimModel.GetStatusAsync(otherRegistration, ct)).Imported);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EarliestMonthlyEvidenceOwnsAQuarterlyClaimEvenBeforePreparation(bool quarterly)
    {
        using var shop = await OpenShopAsync();
        if (quarterly)
        {
            Clock.Set(Utc(2026, 9, 29, 8, 0));
            await DeclareQrmpAsync(shop, new DateOnly(2026, 10, 1));
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var sut = scope.ServiceProvider.GetRequiredService<IGstr2bItcReadModel>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var october = new Gstr2bPeriodKey(shop.ShopId, TestTaxProfile.NewGstin(), new GstReturnMonth(202610));
        var november = october with { ReturnPeriod = new GstReturnMonth(202611) };
        var supplier = AddSupplier(db, shop.ShopId);
        var bill = AddBill(db, october, supplier, "INV-1", new DateOnly(2026, 10, 8), ItcEligibility.Eligible);
        var returnKind = quarterly ? GstPeriodKind.Quarter : GstPeriodKind.Month;
        var period = GstReturnPeriod.Open(shop.ShopId, october.RecipientGstin, GstReturnType.Gstr3b,
            returnKind, october.ReturnPeriod.FirstDay);
        db.GstReturnPeriods.Add(period);

        await AddMatchesAsync(repository, october, [new(bill, Gstr2bItcAvailability.Available)]);
        await AddMatchesAsync(repository, november, [new(bill, Gstr2bItcAvailability.Available)]);
        await db.SaveChangesAsync();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(bill.Id, Assert.Single(await sut.ListClaimsAsync(october, ct)).SupplierBillId);
        var novemberClaims = await sut.ListClaimsAsync(november, ct);
        var novemberBooks = await repository.ListBookCandidatesAsync(november, 100, ct);
        Assert.Equal(quarterly ? 0 : 1, novemberClaims.Count);
        Assert.Equal(quarterly ? 0 : 1, novemberBooks.Count);

        var at = new DateTimeOffset(2027, 1, 12, 0, 0, 0, TimeSpan.Zero);
        var prepared = period.Prepare(new GstReturnFigures("{}", new string('f', 64)), Guid.NewGuid(), at,
            DateOnly.FromDateTime(at.UtcDateTime));
        Assert.False(prepared.IsError);
        await db.SaveChangesAsync();
        Assert.Equal(bill.Id, Assert.Single(await sut.ListClaimsAsync(october, ct)).SupplierBillId);
        Assert.Empty(await sut.ListClaimsAsync(november, ct));
        Assert.Empty(await repository.ListBookCandidatesAsync(november, 100, ct));
    }

    private static Supplier AddSupplier(ApplicationDbContext db, Guid shopId)
    {
        var profile = SupplierGstProfile.Create(SupplierRegistrationType.Regular, TestTaxProfile.NewGstin(), "29", null, null);
        Assert.False(profile.IsError);
        var supplier = Supplier.Create(shopId, "Invoice supplier", null, null, new SupplierAddress(null, null, null),
            profile.Value, isActive: true, isPreferred: false);
        db.Suppliers.Add(supplier);
        return supplier;
    }

    private static SupplierBill AddBill(
        ApplicationDbContext db,
        Gstr2bPeriodKey key,
        Supplier supplier,
        string number,
        DateOnly documentDate,
        ItcEligibility eligibility,
        bool reverseCharge = false)
    {
        var input = new SupplierBillInput(SupplierBillDocumentType.Invoice, SupplierBillSource.Standalone,
            number, documentDate, documentDate, GstReturnMonth.Of(documentDate), TaxRegime.Regular, key.RecipientGstin, "29", "29",
            reverseCharge, 0m, reverseCharge ? 100m : 118m, null);
        var line = new SupplierBillLineInput(null, null, null, "Rice", "10063090", "KGS", 1m, GstSupplyClass.Taxable,
            100m, 18m, 0m, new GstInwardTaxAmounts(0m, 9m, 9m, 0m), eligibility, ItcNature.Inputs);
        var result = SupplierBill.Record(supplier, input, [line], null, Guid.NewGuid(), Now);
        Assert.False(result.IsError, string.Join(", ", result.ErrorsOrEmptyList.Select(error => error.Code)));
        db.SupplierBills.Add(result.Value);
        db.GstInwardLines.AddRange(GstInwardLineProjector.ForSupplierBill(result.Value));
        return result.Value;
    }

    private static async Task<Gstr2bImport> AddMatchesAsync(
        IGstr2bRepository repository, Gstr2bPeriodKey key, IReadOnlyList<PortalMatch> inputs)
    {
        var import = Gstr2bImport.Create(key, 1, Gstr2bSourceFormat.Json, null, null, new string('a', 64), "{}", inputs.Count,
            default, Guid.NewGuid(), Now);
        var lines = new List<Gstr2bLine>();
        var matches = new List<Gstr2bMatch>();
        foreach (var input in inputs)
        {
            var bill = input.Bill;
            var line = Gstr2bLine.Create(import, new Gstr2bDocumentData(Gstr2bSection.B2b, Gstr2bDocumentKind.Invoice,
                input.SupplierGstin ?? bill.SupplierGstin, null, null, null, bill.SupplierDocumentNumber,
                bill.SupplierDocumentDate, null, null, bill.DocumentTotal, "29", bill.ReverseCharge, input.Availability,
                null, new Gstr2bAmounts(100m, 0m, 9m, 9m, 0m), null, null));
            lines.Add(line);
            if (input.IsReportable)
            {
                matches.Add(Gstr2bMatch.Create(import, Assert.IsType<string>(line.MatchKey), input.Outcome,
                    line.Id, bill.Id, Gstr2bDifference.None, default, false));
            }
        }

        repository.AddImport(import, lines);
        await repository.ReplaceMatchesAsync(key, import.Id, matches, TestContext.Current.CancellationToken);
        return import;
    }

    private sealed record PortalMatch(
        SupplierBill Bill,
        Gstr2bItcAvailability Availability,
        Gstr2bMatchOutcome Outcome = Gstr2bMatchOutcome.Matched,
        string? SupplierGstin = null,
        bool IsReportable = true);
}
