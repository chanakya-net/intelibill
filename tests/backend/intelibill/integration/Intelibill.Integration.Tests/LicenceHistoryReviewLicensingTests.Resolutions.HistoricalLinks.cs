using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class LicenceHistoryReviewLicensingTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task History_link_requires_exact_posted_sale_and_has_no_economic_effect()
#pragma warning restore CA1506
    {
        var start = At("2027-01-31T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var owner = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(owner, start, end);

        var (postedOfflineSaleId, onlineSaleId) = await PostOfflineAndOnlineSalesAsync(start, end, owner, actor);

        // Fixture 1: Seed only the outstanding historical review case on the posted sale's retained envelope.
        Guid linkedCaseId;
        Guid noEnvelopeCaseId;
        await using (var db = Open(Migrator))
        {
            var envelope = await db.OfflineSubmissions.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            var issue = ReconciliationIssue.Create(
                actor.Shop, null, envelope.ClientSaleId, envelope.DeviceId, ReconciliationIssueType.LicenseHistoryReview,
                "OfflineLicenceHistory.EvidenceInvalid", "Retained historical review case", actor.User,
                invoiceNumber: envelope.InvoiceNumber, offlineSubmissionId: envelope.Id);
            var noEnv = ReconciliationIssue.Create(
                actor.Shop, null, envelope.ClientSaleId, envelope.DeviceId, ReconciliationIssueType.LicenseHistoryReview,
                "OfflineLicenceHistory.EvidenceMissing", "No envelope case", actor.User,
                invoiceNumber: envelope.InvoiceNumber, offlineSubmissionId: null);
            db.ReconciliationIssues.AddRange(issue, noEnv);
            await db.SaveChangesAsync(Ct);
            linkedCaseId = issue.Id;
            noEnvelopeCaseId = noEnv.Id;
        }

        await VerifyMissingEnvelopeAsync(owner, postedOfflineSaleId, noEnvelopeCaseId);

        await VerifyExistingSaleLinkAsync(owner, actor, postedOfflineSaleId, onlineSaleId, linkedCaseId);

        // Fixture 2: Unlinked historical fixture (pre-envelope posted offline sale + matching unlinked receipt/case).
        Guid unlinkedSaleId;
        Guid unlinkedCaseId;
        await using (var db = Open(Migrator))
        {
            var batch = await db.InventoryBatches.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            var item = await db.Items.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            var soldAt = At("2027-01-25T10:15:30.123456Z");
            var clientSaleId = Guid.NewGuid().ToString("N");
            var invNumber = "A/2627/000900";
            var cmd = new OfflineSaleSyncCommand(
                clientSaleId, invNumber, soldAt, null, null, null, PaymentMethod.Cash, 2m, 0m, 2m, 2m, 0m, 0m, 2m,
                InstantDiscountType.None, 0m, null, null, null, null,
                [new OfflineSaleSyncLineCommand(item.Barcode, "LOT", item.Name, 1m, 1m, 2m, 2m, 0m, false, batch.Id,
                    2m, 0m, 0m, 2m, 0m, 2m, null, null, InstantDiscountType.None, 0m, null)],
                CalculationVersion: 1, IssuedByUserId: actor.User);
            var realHash = OfflineSaleSyncIdempotencyHasher.ComputeHash(actor.Shop, "pre-env-dev", cmd);
            var saleItem = SaleItem.CreateGoods(
                actor.Shop, item.Id, batch.Id, item.Name, item.Barcode, 1m, 1m, 2m, 2m, 0m, false, false,
                originalSalesPrice: 2m, finalSalesPrice: 2m, preTaxAmountBeforeDiscount: 2m,
                taxableAmount: 2m, taxAmount: 0m, totalAmount: 2m);
            var preEnvSale = Sale.Create(
                actor.Shop, actor.User, OfflineSaleSyncIdempotencyHasher.ComputeKey("pre-env-dev", clientSaleId),
                realHash, invNumber, null, null, null, PaymentMethod.Cash, soldAt, BusinessDay.InDefaultZone(soldAt),
                2m, 0m, 2m, 0m, [saleItem], 2m, 2m, 0m, source: SaleSource.Offline,
                clientSaleId: clientSaleId, deviceId: "pre-env-dev", syncedAt: soldAt.AddMinutes(1));
            db.Sales.Add(preEnvSale);
            var env = OfflineSubmission.Record(
                actor.Shop, "pre-env-dev", clientSaleId, invNumber, realHash, OfflineSubmissionPayload.Serialize(cmd),
                soldAt, soldAt.AddMinutes(2), OfflineSubmissionSource.Sync, actor.User, actor.User, actor.User, null, null);
            db.OfflineSubmissions.Add(env);
            var unlinkedCase = ReconciliationIssue.Create(
                actor.Shop, null, clientSaleId, "pre-env-dev", ReconciliationIssueType.LicenseHistoryReview,
                "OfflineLicenceHistory.EvidenceMissing", "Pre-envelope historical match", actor.User,
                invoiceNumber: invNumber, offlineSubmissionId: env.Id);
            db.ReconciliationIssues.Add(unlinkedCase);
            await db.SaveChangesAsync(Ct);
            unlinkedSaleId = preEnvSale.Id;
            unlinkedCaseId = unlinkedCase.Id;
        }

        await VerifyUnlinkedSaleAsync(owner, actor, unlinkedSaleId, unlinkedCaseId);
    }

    private async Task<(Guid postedOfflineSaleId, Guid onlineSaleId)> PostOfflineAndOnlineSalesAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        HttpClient owner,
        Actor actor)
    {
        // Post an offline sale through real signed sync, and also post an unrelated online sale of equal total.
        var saleJson = await BuildIssuedInvoiceAsync(owner, actor, start, end, "valid");
        _clock.Now = end.AddMinutes(2);
        var synced = await SyncInvoiceAsync(owner, saleJson);
        Assert.Equal("created", synced.GetProperty("status").GetString());
        var postedOfflineSaleId = synced.GetProperty("saleId").GetGuid();

        var onlineSaleId = await PostOnlineSaleAsync(start, owner, actor);
        return (postedOfflineSaleId, onlineSaleId);
    }

    private async Task<Guid> PostOnlineSaleAsync(DateTimeOffset start, HttpClient owner, Actor actor)
    {
        // Also seed an online sale with the same amount (2m) while shop is operating.
        _clock.Now = start.AddMinutes(10);
        Guid onlineSaleId;
        await using (var db = Open(Migrator))
        {
            var batch = await db.InventoryBatches.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            var item = await db.Items.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            using var onlineResp = await owner.PostAsJsonAsync("/api/sales", new
            {
                idempotencyKey = $"online-{Guid.NewGuid():N}",
                paymentMethod = "Cash",
                paidAmount = 2m,
                dueAmount = 0m,
                items = new[] { new { barcode = item.Barcode, batchNumber = "LOT", itemName = item.Name, quantity = 1m,
                    costPrice = 1m, salesPrice = 2m, mrp = 2m, taxRatePercent = 0m, isPriceIncludingTax = false,
                    inventoryBatchId = batch.Id, lineType = "Goods" } },
            }, Ct);
            onlineSaleId = (await ReadSuccessAsync(onlineResp)).GetProperty("saleId").GetGuid();
        }

        // Advance into next month and close January (2027-01).
        _clock.Now = At("2027-02-01T12:00:00Z");
        using (var close = await owner.PostAsJsonAsync(
            "/api/posting-periods/2027-01/close",
            new { operationKey = "close-link", reason = "Closed period link test" },
            Ct))
        {
            await ReadSuccessAsync(close);
        }
        return onlineSaleId;
    }

    private static async Task VerifyMissingEnvelopeAsync(
        HttpClient owner,
        Guid postedOfflineSaleId,
        Guid noEnvelopeCaseId)
    {
        // Absent envelope offers NO LinkExistingSale and refuses direct POST.
        var noEnvDetail = await GetCaseDetailAsync(owner, noEnvelopeCaseId);
        Assert.Equal(["Escalate"], noEnvDetail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        using (var noEnvLink = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{noEnvelopeCaseId:D}/resolve", new
        {
            operationId = "no-env-link",
            expectedVersion = noEnvDetail.GetProperty("version").GetUInt32(),
            action = "LinkExistingSale",
            reason = "Absent envelope cannot match",
            linkedOperationId = postedOfflineSaleId,
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noEnvLink.StatusCode);
        }
    }

    private async Task VerifyExistingSaleLinkAsync(
        HttpClient owner,
        Actor actor,
        Guid postedOfflineSaleId,
        Guid onlineSaleId,
        Guid linkedCaseId)
    {
        // Linked envelope case prefers LinkExistingSale alone (no RetryHistoricalLease!) and lists only exact posted sale.
        var detail1 = await GetCaseDetailAsync(owner, linkedCaseId);
        Assert.Equal(["LinkExistingSale", "Escalate"],
            detail1.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        var candidates1 = detail1.GetProperty("linkCandidates").EnumerateArray().ToArray();
        var candidate = Assert.Single(candidates1);
        Assert.Equal(postedOfflineSaleId, candidate.GetProperty("operationId").GetGuid());
        Assert.True(detail1.GetProperty("licenceHistory").GetProperty("linkEligible").GetBoolean());
        Assert.False(detail1.GetProperty("licenceHistory").GetProperty("retryEligible").GetBoolean());

        // Negative match: attempting to link the equal-total online sale fails with SaleIdentityMismatch.
        using (var linkOnline = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{linkedCaseId:D}/resolve", new
        {
            operationId = "link-online-bad",
            expectedVersion = detail1.GetProperty("version").GetUInt32(),
            action = "LinkExistingSale",
            reason = "Online sale must not match",
            linkedOperationId = onlineSaleId,
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, linkOnline.StatusCode);
            Assert.Contains(
                "Reconciliation.SaleIdentityMismatch",
                await linkOnline.Content.ReadAsStringAsync(Ct),
                StringComparison.Ordinal);
        }

        // Positive match in closed January: succeeds with ZERO economic or sequence changes!
        var factsBefore = await ReadEconomicFactsAsync(actor.Shop);
        int sequenceNextBefore;
        await using (var db = Open(Migrator))
        {
            sequenceNextBefore = await db.InvoiceSequences.Where(s => s.ShopId == actor.Shop).SumAsync(s => s.NextNumber, Ct);
        }

        using (var linkOk = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{linkedCaseId:D}/resolve", new
        {
            operationId = "link-exact-ok",
            expectedVersion = detail1.GetProperty("version").GetUInt32(),
            action = "LinkExistingSale",
            reason = "Exact posted offline transaction matched",
            linkedOperationId = postedOfflineSaleId,
        }, Ct))
        {
            var resolved = await ReadSuccessAsync(linkOk);
            Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
            Assert.Equal("LinkExistingSale", resolved.GetProperty("resolution").GetString());
            Assert.Equal(postedOfflineSaleId, resolved.GetProperty("saleId").GetGuid());
            _output.WriteLine(
                $"LicenceHistoryReview link demo: caseId={linkedCaseId} " +
                $"invoice={detail1.GetProperty("invoiceNumber").GetString()} linkedSaleId={postedOfflineSaleId} " +
                $"resolution={resolved.GetProperty("resolution").GetString()} " +
                $"status={resolved.GetProperty("status").GetString()}");
        }

        Assert.Equal(factsBefore, await ReadEconomicFactsAsync(actor.Shop));
        await using (var db = Open(Migrator))
        {
            Assert.Equal(sequenceNextBefore, await db.InvoiceSequences.Where(s => s.ShopId == actor.Shop).SumAsync(s => s.NextNumber, Ct));
        }
    }

    private async Task VerifyUnlinkedSaleAsync(
        HttpClient owner,
        Actor actor,
        Guid unlinkedSaleId,
        Guid unlinkedCaseId)
    {
        var detail2 = await GetCaseDetailAsync(owner, unlinkedCaseId);
        Assert.Equal(["LinkExistingSale", "Escalate"],
            detail2.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal(unlinkedSaleId, detail2.GetProperty("linkCandidates")[0].GetProperty("operationId").GetGuid());
        var factsBefore2 = await ReadEconomicFactsAsync(actor.Shop);
        using (var link2 = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{unlinkedCaseId:D}/resolve", new
        {
            operationId = "link-pre-env-ok",
            expectedVersion = detail2.GetProperty("version").GetUInt32(),
            action = "LinkExistingSale",
            reason = "Matched unlinked pre-envelope offline sale",
            linkedOperationId = unlinkedSaleId,
        }, Ct))
        {
            var resolved2 = await ReadSuccessAsync(link2);
            Assert.Equal("Resolved", resolved2.GetProperty("status").GetString());
            Assert.Equal(unlinkedSaleId, resolved2.GetProperty("saleId").GetGuid());
        }
        Assert.Equal(factsBefore2, await ReadEconomicFactsAsync(actor.Shop));
    }

    [Fact]
    public async Task License_history_review_enforces_uniqueness_rls_and_append_only_observations()
    {
        var (dbName, adminBuilder) = await CreateReviewDatabaseAsync();

        var disposableBuilder = new NpgsqlConnectionStringBuilder(adminBuilder.ConnectionString) { Database = dbName };
        var disposableConn = disposableBuilder.ConnectionString;
        try
        {
            await using var migratorDb = Open(disposableConn);
            await migratorDb.Database.MigrateAsync(Ct);

            // 1. Seed Shop A, Shop B and an envelope.
            var shopA = Shop.Create("Mig Shop A", "1 Main", "Bengaluru", "Karnataka", "560001", null, null, null);
            var shopB = Shop.Create("Mig Shop B", "2 Main", "Bengaluru", "Karnataka", "560001", null, null, null);
            migratorDb.Shops.AddRange(shopA, shopB);
            var now = At("2027-01-20T12:00:00Z");
            var envNew = OfflineSubmission.Record(
                shopA.Id, "dev-mig", "client-new", "A/2627/000002", new string('b', 64), "{}",
                now, now, OfflineSubmissionSource.Sync, Guid.NewGuid(), null, null, null, null);
            migratorDb.OfflineSubmissions.Add(envNew);
            await migratorDb.SaveChangesAsync(Ct);

            var newCase = AddObservedHistoryCase(migratorDb, shopA, envNew);
            await migratorDb.SaveChangesAsync(Ct);

            var obs = LicenseHistoryReviewObservation.Create(
                shopA.Id, newCase.Id, envNew.Id, now, "OfflineLicenceHistory.EvidenceUnsupported", "EvidenceVersionUnsupported", "version");
            migratorDb.LicenseHistoryReviewObservations.Add(obs);
            await migratorDb.SaveChangesAsync(Ct);

            // Duplicate type 15 on same (shop_id, offline_submission_id) must fail unique constraint (23505).
            var dupTyped = ReconciliationIssue.Create(
                shopA.Id, null, "client-new", "dev-mig", ReconciliationIssueType.LicenseHistoryReview,
                "OfflineLicenceHistory.EvidenceInvalid", "Duplicate typed case", Guid.NewGuid(),
                invoiceNumber: "A/2627/000002", offlineSubmissionId: envNew.Id);
            migratorDb.ReconciliationIssues.Add(dupTyped);
            var dupEx = await Assert.ThrowsAsync<DbUpdateException>(() => migratorDb.SaveChangesAsync(Ct));
            Assert.Equal("23505", (dupEx.InnerException as PostgresException)?.SqlState);
            migratorDb.ChangeTracker.Clear();

            // 3. Runtime-role RLS isolation & append-only triggers (UPDATE/DELETE refused).
            await RestrictedRuntimeRole.EnsureAsync(disposableConn);
            await RestrictedRuntimeRole.GrantAsync(disposableConn);
            await using var runtimeConn = new NpgsqlConnection(RestrictedRuntimeRole.ConnectionStringFor(disposableConn));
            await runtimeConn.OpenAsync(Ct);
            await using (var txB = await runtimeConn.BeginTransactionAsync(Ct))
            {
                await using var crossInsert = await PrepareCrossShopObservationAsync(shopA, shopB, envNew, newCase, runtimeConn, txB);
                var rlsEx = await Assert.ThrowsAsync<PostgresException>(() => crossInsert.ExecuteNonQueryAsync(Ct));
                Assert.Equal("42501", rlsEx.SqlState);
                await txB.RollbackAsync(Ct);
            }

            await using (var txA = await runtimeConn.BeginTransactionAsync(Ct))
            {
                await VerifyOwnCaseVisibleAsync(shopA, runtimeConn, txA);

                await using var updateCmd = new NpgsqlCommand(
                    $"UPDATE public.license_history_review_observations SET subreason = 'Edited' WHERE id = '{obs.Id:D}'",
                    runtimeConn,
                    txA);
                await Assert.ThrowsAsync<PostgresException>(() => updateCmd.ExecuteNonQueryAsync(Ct));
                await txA.RollbackAsync(Ct);
            }

            await VerifyObservationDeleteRejectedAsync(shopA, runtimeConn, obs.Id);
        }
        finally
        {
            await DropReviewDatabaseAsync(dbName, adminBuilder, disposableConn);
        }
    }

    private static async Task VerifyObservationDeleteRejectedAsync(Shop shopA, NpgsqlConnection runtimeConn, Guid observationId)
    {
        await using (var txDel = await runtimeConn.BeginTransactionAsync(Ct))
        {
            await SetDeleteTransactionShopAsync(shopA, runtimeConn, txDel);

            await using var deleteCmd = new NpgsqlCommand(
                $"DELETE FROM public.license_history_review_observations WHERE id = '{observationId:D}'", runtimeConn, txDel);
            await Assert.ThrowsAsync<PostgresException>(() => deleteCmd.ExecuteNonQueryAsync(Ct));
            await txDel.RollbackAsync(Ct);
        }
    }

    private static async Task<(string dbName, NpgsqlConnectionStringBuilder adminBuilder)> CreateReviewDatabaseAsync(
)
    {
        await SharedPostgres.StartAsync();
        var dbName = $"licence_history_review_mig_{Guid.NewGuid():N}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(SharedPostgres.Container.GetConnectionString());
        await using (var adminConn = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await adminConn.OpenAsync(Ct);
            await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", adminConn);
            await createCmd.ExecuteNonQueryAsync(Ct);
        }
        return (dbName, adminBuilder);
    }

    private static async Task<NpgsqlCommand> PrepareCrossShopObservationAsync(
        Shop shopA,
        Shop shopB,
        OfflineSubmission envNew,
        ReconciliationIssue newCase,
        NpgsqlConnection runtimeConn,
        NpgsqlTransaction txB)
    {
        await VerifyForeignCaseHiddenAsync(shopB, runtimeConn, txB);

        var crossInsert = new NpgsqlCommand(
            $"INSERT INTO public.license_history_review_observations (id, shop_id, case_id, " +
            $"offline_submission_id, observed_at, reason_code, subreason, fingerprint) VALUES " +
            $"('{Guid.NewGuid():D}', '{shopA.Id:D}', '{newCase.Id:D}', '{envNew.Id:D}', now(), " +
            $"'OfflineLicenceHistory.EvidenceInvalid', 'CrossShop', '{new string('c', 64)}')",
            runtimeConn, txB);
        return crossInsert;
    }

    private static async Task SetDeleteTransactionShopAsync(
        Shop shopA,
        NpgsqlConnection runtimeConn,
        NpgsqlTransaction txDel)
    {
        await using (var setA = new NpgsqlCommand(
            $"SELECT set_config('app.active_shop_id', '{shopA.Id:D}', true)",
            runtimeConn,
            txDel))
        {
            await setA.ExecuteNonQueryAsync(Ct);
        }
    }

    private static async Task DropReviewDatabaseAsync(
        string dbName,
        NpgsqlConnectionStringBuilder adminBuilder,
        string disposableConn)
    {
        SharedPostgres.ClearPoolFor(disposableConn);
        SharedPostgres.ClearPoolFor(RestrictedRuntimeRole.ConnectionStringFor(disposableConn));
        await using var dropConn = new NpgsqlConnection(adminBuilder.ConnectionString);
        await dropConn.OpenAsync(Ct);
        await using var killCmd = new NpgsqlCommand(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid()", dropConn);
        await killCmd.ExecuteNonQueryAsync(Ct);
        await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{dbName}\"", dropConn);
        await dropCmd.ExecuteNonQueryAsync(Ct);
    }
}
