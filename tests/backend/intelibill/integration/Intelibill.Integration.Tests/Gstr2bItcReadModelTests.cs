using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed class Gstr2bItcReadModelTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
#pragma warning restore CA1506
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 8, 0, 0, TimeSpan.Zero);

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ClaimEvidence_UsesAvailablePortalLinesAndEligibleBookTax()
#pragma warning restore CA1506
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
            (null, suppressed.Id), suppressed.SupplierGstin, (Guid.NewGuid(), Now));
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

    [Theory]
    [InlineData("itcavl", Gstr2bItcAvailability.Available)]
    [InlineData("itcrev", Gstr2bItcAvailability.Reversal)]
    public async Task AmendmentPortalTotalsUseThePublishedDeltaAndNeverTheRevisedDocumentValue(
        string summaryGroup, Gstr2bItcAvailability availability)
    {
        using var shop = await OpenShopAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var sut = scope.ServiceProvider.GetRequiredService<IGstr2bItcReadModel>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var key = new Gstr2bPeriodKey(shop.ShopId, TestTaxProfile.NewGstin(), new GstReturnMonth(202610));
        var monthly = key with { ReturnPeriod = new GstReturnMonth(202611) };
        var statement = JsonSerializer.Serialize(new
        {
            data = new
            {
                docdata = new { },
                itcsumm = new Dictionary<string, object>
                {
                    [summaryGroup] = new { nonrevsup = new { b2ba = new { igst = "-20.00", cgst = 0, sgst = 0, cess = 0 } } },
                },
            }
        });
        var supplierGstin = TestTaxProfile.NewGstin();
        AddAmendment(repository, key, supplierGstin, statement, availability: availability);
        AddAmendment(repository, monthly, supplierGstin, "{}");
        await db.SaveChangesAsync();

        var ct = TestContext.Current.CancellationToken;
        var totals = await sut.GetAutoPopulatedTotalsAsync(key, ct);
        var delta = Assert.Single(totals.Buckets);
        Assert.Equal(-20m, delta.Amounts.Igst);
        Assert.Equal(availability, delta.Availability);
        Assert.Empty(totals.AmendmentsNeedingPortalSummary);
        var noPortalSummary = await sut.GetAutoPopulatedTotalsAsync(monthly, ct);
        Assert.Empty(noPortalSummary.Buckets);
        Assert.Equal(Gstr2bSection.B2ba, Assert.Single(noPortalSummary.AmendmentsNeedingPortalSummary));
    }

    [Fact]
    public async Task MixedIsdAmendmentsUseThePortalDeltaOnce()
    {
        using var shop = await OpenShopAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var sut = scope.ServiceProvider.GetRequiredService<IGstr2bItcReadModel>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var key = new Gstr2bPeriodKey(shop.ShopId, TestTaxProfile.NewGstin(), new GstReturnMonth(202610));
        const string statement = """
            {"docdata":{},"itcsumm":{"itcavl":{"isdsup":{"isda":{"igst":20,"cgst":0,"sgst":0,"cess":0}}}}}
            """;
        var supplierGstin = TestTaxProfile.NewGstin();
        AddAmendment(repository, key, supplierGstin, statement, Gstr2bSection.Isda,
            [Gstr2bDocumentKind.IsdDocument, Gstr2bDocumentKind.DebitNote]);
        await db.SaveChangesAsync();

        var totals = await sut.GetAutoPopulatedTotalsAsync(key, TestContext.Current.CancellationToken);
        var bucket = Assert.Single(totals.Buckets);
        Assert.Equal(2, bucket.DocumentCount);
        Assert.Equal(20m, bucket.Amounts.Igst);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static void AddAmendment(
        IGstr2bRepository repository, Gstr2bPeriodKey key, string supplierGstin, string statement,
        Gstr2bSection section = Gstr2bSection.B2ba, Gstr2bDocumentKind[]? kinds = null,
        Gstr2bItcAvailability availability = Gstr2bItcAvailability.Available)
#pragma warning restore IB1004
    {
        var documentKinds = kinds ?? [Gstr2bDocumentKind.Invoice];
        var import = Gstr2bImport.Create(
            key,
            1,
            (Gstr2bSourceFormat.Json, null, null),
            (new string('a', 64), statement),
            (documentKinds.Length, default),
            (Guid.NewGuid(), Now));
        var lines = documentKinds.Select(kind => Gstr2bLine.Create(import, new Gstr2bDocumentData(section, kind,
            supplierGstin, null, null, null, "INV-1", new DateOnly(2026, 9, 8), "INV-1", new DateOnly(2026, 9, 8),
            580m, "29", false, availability, null, new Gstr2bAmounts(500m, 80m, 0m, 0m, 0m), null, null)))
            .ToArray();
        repository.AddImport(import, lines);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task CandidateBooks_KeepOlderUnclaimedAndOmitPriorQuarterClaimsAndOtherRegistrations()
#pragma warning restore CA1506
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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EarliestMonthlyEvidenceOwnsAQuarterlyClaimEvenBeforePreparation(bool quarterly)
#pragma warning restore CA1506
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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaterPreparedWorksheetReservesOnlyTheCreditSupportedInThatPeriod(bool partial)
#pragma warning restore CA1506
    {
        using var shop = await OpenShopAsync();
        var gstin = await ScalarAsync<string>("SELECT gst_number FROM shops WHERE id = @id", ("id", shop.ShopId));
        var january = new Gstr2bPeriodKey(shop.ShopId, gstin, new GstReturnMonth(202601));
        var february = january with { ReturnPeriod = new GstReturnMonth(202602) };
        var februaryKey = new GstReturnPeriodKey(shop.ShopId, gstin, GstReturnType.Gstr3b, GstPeriodKind.Month,
            february.ReturnPeriod.FirstDay, february.ReturnPeriod.LastDay);
        var januaryKey = februaryKey with { PeriodStart = january.ReturnPeriod.FirstDay, PeriodEnd = january.ReturnPeriod.LastDay };

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var worksheet = scope.ServiceProvider.GetRequiredService<IGstr3bSourceReader>();
        var ct = TestContext.Current.CancellationToken;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);
        var bill = AddBill(db, january, AddSupplier(db, shop.ShopId), "INV-501", new DateOnly(2026, 1, 8), ItcEligibility.Eligible);
        await AddMatchesAsync(repository, january, [new(bill, Gstr2bItcAvailability.Available)]);
        var firstClaim = partial ? 8.5m : 9m;
        await AddMatchesAsync(repository, february, [new(bill, Gstr2bItcAvailability.Available, Cgst: firstClaim)]);
        await db.SaveChangesAsync(ct);

        var available = await worksheet.ReadAsync(februaryKey, ct);
        Assert.Equal(firstClaim, available.InwardComparison.EligibleClaims.Cgst);
        Assert.Equal(bill.Id, Assert.Single(available.InwardComparison.ClaimedCredits ?? []).BillId);
        var figures = new Gstr3bFiguresSource(worksheet, scope.ServiceProvider.GetRequiredService<Gstr3bWorksheetBuilder>());
        var snapshot = await figures.ComputeAsync(februaryKey, ct);
        Assert.False(snapshot.IsError);
        var prepared = GstReturnPeriod.Open(shop.ShopId, gstin, GstReturnType.Gstr3b, GstPeriodKind.Month, februaryKey.PeriodStart);
        var result = prepared.Prepare(snapshot.Value, Guid.NewGuid(), Now, new DateOnly(2026, 11, 18));
        Assert.False(result.IsError);
        db.GstReturnPeriods.Add(prepared);
        await db.SaveChangesAsync(ct);

        var earlier = await worksheet.ReadAsync(januaryKey, ct);
        Assert.Equal(9m - firstClaim, earlier.InwardComparison.EligibleClaims.Cgst);
        Assert.Equal(partial ? 1 : 0, earlier.InwardComparison.ClaimedCredits?.Count ?? 0);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task CombinedQuarterStatementCanMatchABillInAnOldInterimImport()
#pragma warning restore CA1506
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 9, 29, 8, 0));
        await DeclareQrmpAsync(shop, new DateOnly(2026, 10, 1));
        var gstin = await ScalarAsync<string>("SELECT gst_number FROM shops WHERE id = @id", ("id", shop.ShopId));
        var october = new Gstr2bPeriodKey(shop.ShopId, gstin, new GstReturnMonth(202610));
        var december = october with { ReturnPeriod = new GstReturnMonth(202612) };
        var reportKey = new GstReturnPeriodKey(shop.ShopId, gstin, GstReturnType.Gstr3b, GstPeriodKind.Quarter,
            october.ReturnPeriod.FirstDay, december.ReturnPeriod.LastDay);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var worksheet = scope.ServiceProvider.GetRequiredService<IGstr3bSourceReader>();
        var ct = TestContext.Current.CancellationToken;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);
        var bill = AddBill(db, october, AddSupplier(db, shop.ShopId), "INV-602", new DateOnly(2026, 10, 8), ItcEligibility.Eligible);
        await AddMatchesAsync(repository, october, [new(bill, Gstr2bItcAvailability.Available)]);
        await db.SaveChangesAsync(ct);

        Assert.Contains(await repository.ListBookCandidatesAsync(december, 100, ct), candidate => candidate.SupplierBillId == bill.Id);
        Assert.Null((await worksheet.ReadAsync(reportKey, ct)).InwardComparison.Statement);

        await AddMatchesAsync(repository, december, [new(bill, Gstr2bItcAvailability.Available)]);
        await db.SaveChangesAsync(ct);
        var combined = await worksheet.ReadAsync(reportKey, ct);

        Assert.Equal("2026-12", combined.InwardComparison.Statement?.Period);
        Assert.Equal(bill.Id, Assert.Single(combined.InwardComparison.ClaimedCredits ?? []).BillId);
        Assert.Equal(9m, combined.InwardComparison.EligibleClaims.Cgst);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task BillVoidedAfterAFiledClaim_IsTakenBackOnceInTheVoidMonthsTable4B2()
#pragma warning restore CA1506
    {
        using var shop = await OpenShopAsync();
        var gstin = await ScalarAsync<string>("SELECT gst_number FROM shops WHERE id = @id", ("id", shop.ShopId));
        var january = new Gstr2bPeriodKey(shop.ShopId, gstin, new GstReturnMonth(202601));
        var januaryKey = new GstReturnPeriodKey(shop.ShopId, gstin, GstReturnType.Gstr3b, GstPeriodKind.Month,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));
        var februaryKey = januaryKey with { PeriodStart = new DateOnly(2026, 2, 1), PeriodEnd = new DateOnly(2026, 2, 28) };
        var marchKey = januaryKey with { PeriodStart = new DateOnly(2026, 3, 1), PeriodEnd = new DateOnly(2026, 3, 31) };
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var worksheet = scope.ServiceProvider.GetRequiredService<IGstr3bSourceReader>();
        var builder = scope.ServiceProvider.GetRequiredService<Gstr3bWorksheetBuilder>();
        var ct = TestContext.Current.CancellationToken;
        var actor = Guid.NewGuid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);
        var bill = AddBill(db, january, AddSupplier(db, shop.ShopId), "INV-701", new DateOnly(2026, 1, 8), ItcEligibility.Eligible);
        await AddMatchesAsync(repository, january, [new(bill, Gstr2bItcAvailability.Available)]);
        await db.SaveChangesAsync(ct);
        await FileAsync(db, new Gstr3bFiguresSource(worksheet, builder), januaryKey, actor, ct);

        Assert.False(bill.Void("Supplier cancelled the invoice", actor, Now).IsError);
        var originals = await db.GstInwardLines.Where(line => line.SupplierBillId == bill.Id).ToListAsync(ct);
        db.GstInwardLines.AddRange(GstInwardLineProjector.ForReversal(
            originals, new DateOnly(2026, 2, 10), new GstReturnMonth(202602), actor, Now));
        await db.SaveChangesAsync(ct);

        var february = await worksheet.ReadAsync(februaryKey, ct);
        var march = await worksheet.ReadAsync(marchKey, ct);

        Assert.Equal(new Gstr3bAmounts(0m, 0m, 9m, 9m, 0m), february.VoidedClaimReversals);
        var reversal = Assert.Single(builder.Build(february).Rows, row => row.Code == "R4B2");
        Assert.Equal(new Gstr3bAmounts(0m, 0m, 9m, 9m, 0m), reversal.Books);
        Assert.Equal(default, march.VoidedClaimReversals);
    }

    private static async Task FileAsync(
        ApplicationDbContext db, Gstr3bFiguresSource figures, GstReturnPeriodKey key, Guid actor, CancellationToken ct)
    {
        var snapshot = await figures.ComputeAsync(key, ct);
        Assert.False(snapshot.IsError);
        var period = GstReturnPeriod.Open(key.ShopId, key.Gstin, GstReturnType.Gstr3b, GstPeriodKind.Month, key.PeriodStart);
        var today = new DateOnly(2026, 11, 18);
        Assert.False(period.Prepare(snapshot.Value, actor, Now, today).IsError);
        var filed = period.File(snapshot.Value, snapshot.Value.Hash, "AA291026123456A", key.PeriodEnd.AddDays(15), actor, Now, today);
        Assert.False(filed.IsError);
        db.GstReturnPeriods.Add(period);
        await db.SaveChangesAsync(ct);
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

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static SupplierBill AddBill(
        ApplicationDbContext db,
        Gstr2bPeriodKey key,
        Supplier supplier,
        string number,
        DateOnly documentDate,
        ItcEligibility eligibility,
        bool reverseCharge = false)
#pragma warning restore IB1004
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
        var import = Gstr2bImport.Create(
            key,
            1,
            (Gstr2bSourceFormat.Json, null, null),
            (new string('a', 64), "{}"),
            (inputs.Count, default),
            (Guid.NewGuid(), Now));
        var lines = new List<Gstr2bLine>();
        var matches = new List<Gstr2bMatch>();
        foreach (var input in inputs)
        {
            var bill = input.Bill;
            var line = Gstr2bLine.Create(import, new Gstr2bDocumentData(Gstr2bSection.B2b, Gstr2bDocumentKind.Invoice,
                input.SupplierGstin ?? bill.SupplierGstin, null, null, null, bill.SupplierDocumentNumber,
                bill.SupplierDocumentDate, null, null, bill.DocumentTotal, "29", bill.ReverseCharge, input.Availability,
                null, new Gstr2bAmounts(100m, 0m, input.Cgst, 9m, 0m), null, null));
            lines.Add(line);
            if (input.IsReportable)
            {
                matches.Add(Gstr2bMatch.Create(import, Assert.IsType<string>(line.MatchKey), input.Outcome,
                    (line.Id, bill.Id), (Gstr2bDifference.None, default), false));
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
        bool IsReportable = true,
        decimal Cgst = 9m);
}
