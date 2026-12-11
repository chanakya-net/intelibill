using Intelibill.Application.Features.OfflineSalesSnapshot.Services;
using Intelibill.Application.Features.OfflineSalesSnapshot.DTOs;
using Intelibill.Infrastructure.Services.Expiry;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

public sealed partial class ExpiryOfflineTests
{
    [Fact]
    public async Task Snapshot_BoundedPagesPersistProofBeforePublishingAndOnlyCompleteAfterAllRows()
    {
        var seed = await Seed();
        await using (var db = Db())
        {
            var source = await db.InventoryBatches.SingleAsync(x => x.Id == seed.Batch);
            for (var i = 0; i < 104; i++)
            {
                db.Add(
                    InventoryBatch.Create(
                        seed.Shop,
                        source.ItemId,
                        $"snapshot-{i}",
                        10,
                        1,
                        2,
                        2,
                        0,
                        false,
                        IssueDate.AddDays(1),
                        null,
                        null,
                        seed.Owner).Value);
            }

            await db.SaveChangesAsync();
        }
        await using var capture = Db();
        var snapshotId = Guid.NewGuid();
        var count = 0;
        var complete = false;
        await foreach (var record in Snapshot(capture).StreamAsync(seed.Shop, snapshotId, DateTimeOffset.UtcNow, default))
        {
            if (record is OfflineSalesSnapshotBatchRecord batch)
            {
                Assert.False(complete);
                await using var observer = Db();
                Assert.True(
                    await observer.OfflineExpiryEvidence.AnyAsync(x => x.Id == batch.Batch.ExpiryEvidenceId && x.SnapshotId == snapshotId));
                count++;
            }
            if (record is OfflineSalesSnapshotCompleteRecord done)
            { complete = true; Assert.Equal(105, done.Complete.BatchCount); }
        }
        Assert.True(complete);
        Assert.Equal(105, count);
    }
    [Fact]
    public async Task Snapshot_TruncationOrCatalogEditNeverEmitsCompletion()
    {
        var seed = await Seed();
        await using var capture = Db();
        var records = Snapshot(capture).StreamAsync(seed.Shop, Guid.NewGuid(), DateTimeOffset.UtcNow, default).GetAsyncEnumerator();
        await using (records)
        {
            Assert.True(await records.MoveNextAsync());
            Assert.IsType<OfflineSalesSnapshotMetadataRecord>(records.Current);
            Assert.True(await records.MoveNextAsync());
            Assert.IsType<OfflineSalesSnapshotBatchRecord>(records.Current);
            await using var edit = Db();
            var policies = new ExpiryPolicyRepository(edit);
            var state = (await policies.GetStateAsync(seed.Shop, default))!;
            var version = state.Advance(true);
            await policies.AddRevisionAsync(
                ExpiryPolicyRevision.Create(
                    seed.Shop,
                    null,
                    version,
                    new(version, ExpiryMode.Ignore, false, true, 7, false),
                    seed.Owner,
                    "catalog changed during stream",
                    DateTimeOffset.UtcNow),
                default);
            await edit.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () =>
                {
                    while (await records.MoveNextAsync())
                    {
                        Assert.IsNotType<OfflineSalesSnapshotCompleteRecord>(records.Current);
                    }
                });
        }
        // A consumer which stops at a lot sees persisted evidence but never a completion marker.
        await using var interrupted = Snapshot(
            capture).StreamAsync(seed.Shop, Guid.NewGuid(), DateTimeOffset.UtcNow, default).GetAsyncEnumerator();
        Assert.True(await interrupted.MoveNextAsync());
        Assert.IsType<OfflineSalesSnapshotMetadataRecord>(interrupted.Current);
        Assert.True(await interrupted.MoveNextAsync());
        Assert.IsType<OfflineSalesSnapshotBatchRecord>(interrupted.Current);
    }
    [Fact]
    public async Task PartialNewEvidence_CannotMixWithLegacyIgnoreFallback()
    {
        var seed = await Seed();
        await using var db = Db();
        var request = await Request(db, seed);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE expiry_policy_revisions DISABLE TRIGGER expiry_policy_revisions_immutable");
        await db.Database.ExecuteSqlAsync($"DELETE FROM expiry_policy_revisions WHERE shop_id = {seed.Shop} AND catalog_version = 2");
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE expiry_policy_revisions SET pre_feature_baseline = true, actor_user_id = NULL WHERE shop_id =
            {seed.Shop} AND catalog_version = 1
            """);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE expiry_policy_revisions ENABLE TRIGGER expiry_policy_revisions_immutable");
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE shop_expiry_states SET catalog_version = 1, default_policy_version = 1, pre_feature_baseline = true
            WHERE shop_id = {seed.Shop}
            """);
        var proof = OfflineExpiryEvidence.Capture(Guid.NewGuid(), request.Line.Batch!, ExpiryPolicy.Default, 1, Captured);
        db.Add(proof);
        await db.SaveChangesAsync();
        var line = request.Request.Sale.Items[0];
        var complete = line with { ExpiryEvidence = new(proof.Id, 1, 1, IssueDate, IssueDate.AddDays(1), "Allowed") };
        var result = await Authority(
            db).ValidateAsync(
                request.Request with { Sale = request.Request.Sale with { Items = [complete, line with { ExpiryEvidence = null }] } },
                [request.Line, request.Line],
                default);
        Assert.True(result.IsError);
    }

    [Fact]
    public async Task DefaultEdit_UnrelatedToRetainedItemOverrideDoesNotInvalidateIssue()
    {
        var seed = await Seed();
        await using var db = Db();
        var request = await Request(db, seed);
        var policies = new ExpiryPolicyRepository(db);
        var state = (await policies.GetStateAsync(seed.Shop, default))!;
        var version = state.Advance();
        var overridePolicy = new ExpiryPolicy(version, ExpiryMode.Block, false, true, 7, false);
        await policies.AddRevisionAsync(
            ExpiryPolicyRevision.Create(
                seed.Shop,
                request.Line.Item!.Id,
                version,
                overridePolicy,
                seed.Owner,
                "item override",
                Captured.AddMinutes(-1)),
            default);
        var proof = OfflineExpiryEvidence.Capture(Guid.NewGuid(), request.Line.Batch!, overridePolicy, version, Captured);
        db.Add(proof);
        await db.SaveChangesAsync();
        var next = state.Advance(true);
        await policies.AddRevisionAsync(
            ExpiryPolicyRevision.Create(
                seed.Shop,
                null,
                next,
                new(next, ExpiryMode.Ignore, false, true, 7, false),
                seed.Owner,
                "different default",
                Captured.AddMinutes(5)),
            default);
        await db.SaveChangesAsync();
        var frozen = request.Request.Sale.Items[
            0] with
        { ExpiryEvidence = new(proof.Id, version, version, IssueDate, IssueDate.AddDays(1), "Expiry.ExpiringSoon") };
        Assert.False(
            (await Authority(
                db).ValidateAsync(
                    request.Request with { Sale = request.Request.Sale with { Items = [frozen] } },
                    [request.Line],
                    default)).IsError);
    }

    [Fact]
    public async Task PostedSaleLink_RequiresExactEnvelopeHashAndRetainedDecisions()
    {
        var seed = await Seed();
        await using var db = Db();
        var request = await Request(db, seed);
        var payload = request.Request.Sale;
        var hash = OfflineSaleSyncIdempotencyHasher.ComputeHash(seed.Shop, "device", payload);
        var sale = Sale.Create(seed.Shop, seed.Owner, "key", hash, payload.InvoiceNumber, null, null, null, PaymentMethod.Cash, Issued,
            new(
                IssueDate,
                "Asia/Kolkata"),
                2,
                0,
                2,
                0,
                [SaleItem.CreateGoods(
                    seed.Shop,
                    request.Line.Item!.Id,
                    seed.Batch,
                    request.Line.Item.Name,
                    request.Line.Item.Barcode,
                    1,
                    1,
                    2,
                    2,
                    0,
                    false,
                    false)],
                source: SaleSource.Offline,
                clientSaleId: "client",
                deviceId: "device",
                syncedAt: request.Request.Now);
        var original = OfflineSubmission.Record(
            seed.Shop,
            "device",
            "client",
            payload.InvoiceNumber,
            hash,
            OfflineSubmissionPayload.Serialize(payload),
            Issued,
            request.Request.Now,
            OfflineSubmissionSource.Sync,
            seed.Owner,
            seed.Owner,
            seed.Owner,
            null,
            null);
        Assert.False(await Authority(db).VerifiesPostedSaleAsync(original, sale, default));
        var decisions = await Authority(db).ValidateAsync(request.Request, [request.Line], default);
        Assert.False(decisions.IsError);
        sale.AttachExpiryDecisions(decisions.Value);
        Assert.True(await Authority(db).VerifiesPostedSaleAsync(original, sale, default));
        var tampered = OfflineSubmission.Record(
            seed.Shop,
            "device",
            "client",
            payload.InvoiceNumber,
            hash,
            OfflineSubmissionPayload.Serialize(payload with { TotalAmount = 999m, PaidAmount = 999m }),
            Issued,
            request.Request.Now,
            OfflineSubmissionSource.Sync,
            seed.Owner,
            seed.Owner,
            seed.Owner,
            null,
            null);
        Assert.False(await Authority(db).VerifiesPostedSaleAsync(tampered, sale, default));
    }
    [Fact]
    public async Task Evidence_CompositeTenantForeignKeyRejectsCrossShopBatch()
    {
        var seed = await Seed();
        var other = await Seed();
        await using var db = Db();
        var request = await Request(db, seed);
        var proof = OfflineExpiryEvidence.Capture(
            Guid.NewGuid(),
            request.Line.Batch!,
            new(2, ExpiryMode.Block, false, true, 7, true),
            2,
            Captured);
        typeof(OfflineExpiryEvidence).GetProperty(nameof(OfflineExpiryEvidence.ShopId))!.SetValue(proof, other.Shop);
        db.Add(proof);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(Npgsql.PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<Npgsql.PostgresException>(error.InnerException).SqlState);
    }
}
