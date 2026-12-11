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
    [Fact]
    public async Task Unproven_or_suspended_history_cannot_resolve()
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var owner = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(owner, start, end);
        using var otherShopOwner = CreateClient(host);
        await OpenHistoricalShopAsync(otherShopOwner, start, end);
        using var staff = await CreateStaffClientAsync(host, actor.Shop, start.AddDays(400));
        using var ownerSession2 = await CreateSecondSessionClientAsync(host, actor, start.AddDays(400));

        var (caseId, version) = await ArrangeUnsupportedEvidenceHoldAsync(start, end, owner, actor, otherShopOwner, staff);

        // 4. Observe-only / legacy hold without historical coverage cannot resolve even after a later renewal.
        _clock.Now = start;
        using var obsClient = CreateClient(host);
        var obsActor = await OpenHistoricalShopAsync(obsClient, start, end, enforce: false);
        _clock.Now = end.AddMinutes(5);
        Guid legacyHoldId;
        await using (var db = Open(Migrator))
        {
            var issue = await SeedHistoryObservationAsync(start, obsActor, db);
            await db.SaveChangesAsync(Ct);
            legacyHoldId = issue.Id;
        }
        await VerifyEscalationAfterRenewalAsync(end, obsClient, obsActor, legacyHoldId);

        // 5. Commit an Escalate operation with opKey, then verify replay is BLOCKED when authority is lost:
        //    security suspension, revoked session, suspended membership, disabled login.
        _clock.Now = end.AddMinutes(6);
        var committedOpId = "committed-escalate-op";
        var escalatePayload = new
        {
            operationId = committedOpId,
            expectedVersion = version,
            action = "Escalate",
            reason = "Escalate before authority loss checks",
        };
        using (var okEsc = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", escalatePayload, Ct))
        {
            await ReadSuccessAsync(okEsc);
        }

        // 5a. Security suspension blocks GET, POST, and replay of committed operation.
        await ApplyAsync(actor.Binding, end.AddDays(1), revision: 2, restriction: "Security");
        await AssertProblemAsync(await owner.GetAsync($"/api/offline-reconciliation/{caseId:D}", Ct),
            HttpStatusCode.Forbidden, "Licence.SecuritySuspended");
        await AssertProblemAsync(await owner.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", escalatePayload, Ct),
            HttpStatusCode.Forbidden, "Licence.SecuritySuspended");

        // Release security suspension with reviewed release revision (3 releasing 2) so owner can continue testing identity loss.
        await ApplyWithReleaseAsync(actor.Binding, end.AddDays(5), revision: 3, releasedRevision: 2);
        using (var replayedOk = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", escalatePayload, Ct))
        {
            await ReadSuccessAsync(replayedOk);
        }

        await VerifyRevokedSessionReplayAsync(actor, owner, ownerSession2, caseId, escalatePayload);

        await VerifySuspensionAndDisabledLoginAsync(actor, ownerSession2, caseId, escalatePayload);

        await VerifyOriginalCaseUnresolvedAsync(actor, caseId, obsActor);
    }

    private async Task VerifySuspensionAndDisabledLoginAsync<T>(
        Actor actor, HttpClient ownerSession2, Guid caseId, T escalatePayload)
    {
        // 5c. Suspended membership blocks replay.
        await using (var db = Open(Migrator))
        {
            var m = await db.ShopMemberships.SingleAsync(x => x.ShopId == actor.Shop && x.UserId == actor.User, Ct);
            m.ChangeAuthority(m.Role, MembershipStatus.Suspended);
            await db.SaveChangesAsync(Ct);
        }
        using (var suspendedReplay = await ownerSession2.PostAsJsonAsync(
            $"/api/offline-reconciliation/{caseId:D}/resolve",
            escalatePayload,
            Ct))
        {
            Assert.Contains(
                suspendedReplay.StatusCode,
                new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        }

        // 5d. Disabled login (user deactivated) blocks replay even if membership were active.
        await using (var db = Open(Migrator))
        {
            var m = await db.ShopMemberships.SingleAsync(x => x.ShopId == actor.Shop && x.UserId == actor.User, Ct);
            m.ChangeAuthority(m.Role, MembershipStatus.Active);
            var u = await db.Users.SingleAsync(x => x.Id == actor.User, Ct);
            u.SetLoginEnabled(false);
            await db.SaveChangesAsync(Ct);
        }
        using (var disabledReplay = await ownerSession2.PostAsJsonAsync(
            $"/api/offline-reconciliation/{caseId:D}/resolve",
            escalatePayload,
            Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, disabledReplay.StatusCode);
        }
    }

    private async Task VerifyRevokedSessionReplayAsync<T>(
        Actor actor, HttpClient owner, HttpClient ownerSession2, Guid caseId, T escalatePayload)
    {
        // 5b. Revoked session blocks replay on old session while same-issuer second session remains authorized.
        await using (var db = Open(Migrator))
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE auth_sessions SET revoked_at = {_clock.Now} WHERE id = {actor.Session}", Ct);
        }
        using (var revokedReplay = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", escalatePayload, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revokedReplay.StatusCode);
        }

        using (var session2Replay = await ownerSession2.PostAsJsonAsync(
            $"/api/offline-reconciliation/{caseId:D}/resolve",
            escalatePayload,
            Ct))
        {
            await ReadSuccessAsync(session2Replay);
        }
    }

    private async Task<(Guid caseId, uint version)> ArrangeUnsupportedEvidenceHoldAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        HttpClient owner,
        Actor actor,
        HttpClient otherShopOwner,
        HttpClient staff)
    {
        // 1. Unsupported evidence hold: issue both invoices while operating, then advance past expiry.
        var sale = await BuildIssuedInvoiceAsync(owner, actor, start, end, "unsupported");
        var staffSale = await BuildIssuedInvoiceAsync(owner, actor, start, end, "unsupported", device: "licence-history-review-staff-dev");
        _clock.Now = end.AddMinutes(5);
        var held = await SyncInvoiceAsync(owner, sale);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseDetailAsync(owner, caseId);
        Assert.Equal(["Escalate"], detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());

        var version = await VerifyForbiddenResolutionsAsync(owner, otherShopOwner, staff, staffSale, caseId, detail);
        return (caseId, version);
    }

    private async Task VerifyOriginalCaseUnresolvedAsync(Actor actor, Guid caseId, Actor obsActor)
    {
        // Original case remains unresolved and zero sales were created.
        await using (var db = Open(Migrator))
        {
            var originalCase = await db.ReconciliationIssues.SingleAsync(x => x.Id == caseId, Ct);
            Assert.Equal(ReconciliationCaseStatus.Escalated, originalCase.Status);
            Assert.False(await db.Sales.AnyAsync(x => x.ShopId == actor.Shop, Ct));
            Assert.False(await db.Sales.AnyAsync(x => x.ShopId == obsActor.Shop, Ct));
        }
    }

    private static async Task<uint> VerifyForbiddenResolutionsAsync(
        HttpClient owner,
        HttpClient otherShopOwner,
        HttpClient staff,
        JsonNode staffSale,
        Guid caseId,
        JsonElement detail)
    {
        var version = detail.GetProperty("version").GetUInt32();
        foreach (var badAction in new[]
        {
            "PostAnyway", "Redate", "Renumber", "Delete", "RetryHistoricalLease",
            "LinkExistingSale", "AcknowledgeVariance", "LinkStockCorrection", "ReconcileTillSale",
        })
        {
            using var res = await owner.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
            {
                operationId = Guid.NewGuid().ToString("N"),
                expectedVersion = version,
                action = badAction,
                reason = "Unsupported action attempt",
                linkedOperationId = Guid.NewGuid(),
            }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        // 2. Staff cannot see owner's case (404), and on their own case cannot take non-Escalate actions (403).
        using (var staffGetOwner = await staff.GetAsync($"/api/offline-reconciliation/{caseId:D}", Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, staffGetOwner.StatusCode);
        }

        using (var staffPostOwner = await staff.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = Guid.NewGuid().ToString("N"),
            expectedVersion = version,
            action = "Escalate",
            reason = "Staff probing",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, staffPostOwner.StatusCode);
        }

        var staffUserId = Guid.Parse(new JwtSecurityToken(staff.DefaultRequestHeaders.Authorization!.Parameter!).Subject);
        staffSale["issuedByUserId"] = staffUserId;
        var staffHeld = await SyncInvoiceAsync(staff, staffSale, device: "licence-history-review-staff-dev");
        var staffCaseId = staffHeld.GetProperty("reviewCaseId").GetGuid();
        var staffDetail = await GetCaseDetailAsync(staff, staffCaseId);
        Assert.Equal(["Escalate"], staffDetail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        using (var staffForbidden = await staff.PostAsJsonAsync($"/api/offline-reconciliation/{staffCaseId:D}/resolve", new
        {
            operationId = Guid.NewGuid().ToString("N"),
            expectedVersion = staffDetail.GetProperty("version").GetUInt32(),
            action = "RetryHistoricalLease",
            reason = "Staff attempting retry",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, staffForbidden.StatusCode);
        }

        // 3. Another shop cannot read or resolve this case (404).
        using (var crossGet = await otherShopOwner.GetAsync($"/api/offline-reconciliation/{caseId:D}", Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, crossGet.StatusCode);
        }

        using (var crossPost = await otherShopOwner.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = Guid.NewGuid().ToString("N"),
            expectedVersion = version,
            action = "Escalate",
            reason = "Cross tenant",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, crossPost.StatusCode);
        }
        return version;
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private static async Task<ReconciliationIssue> SeedHistoryObservationAsync(
        DateTimeOffset start,
        Actor obsActor,
        ApplicationDbContext db)
#pragma warning restore CA1506
    {
        var obsYear = FiscalYear.ForDate(start);
        var seq = await db.InvoiceSequences.FirstOrDefaultAsync(
            x => x.ShopId == obsActor.Shop && x.FiscalYearStart == obsYear.StartYear && x.SeriesCode == "A", Ct);
        if (seq is null)
        {
            var obsShop = await db.Shops.SingleAsync(x => x.Id == obsActor.Shop, Ct);
            seq = InvoiceSequence.Open(obsActor.Shop, obsShop.SellerRegistrationKey, "A", obsYear);
            db.InvoiceSequences.Add(seq);
        }
        var legacyLease = InvoiceLease.Create(
            obsActor.Shop, seq.Id, "legacy-dev", 2026, "A/2627/", 1, 25, 6,
            start.AddDays(-5), start.AddDays(2), reservedByUserId: null, reservedBySessionId: null);
        db.InvoiceLeases.Add(legacyLease);
        var batch = await db.InventoryBatches.SingleAsync(x => x.ShopId == obsActor.Shop, Ct);
        var item = await db.Items.SingleAsync(x => x.ShopId == obsActor.Shop, Ct);
        var legacyCmd = new OfflineSaleSyncCommand(
            Guid.NewGuid().ToString("N"), "A/2627/000001", start.AddDays(-3), null, null, null,
            PaymentMethod.Cash, 2m, 0m, 2m, 2m, 0m, 0m, 2m, InstantDiscountType.None, 0m, null, null, null, null,
            [new OfflineSaleSyncLineCommand(item.Barcode, "LOT", item.Name, 1m, 1m, 2m, 2m, 0m, false, batch.Id,
                2m, 0m, 0m, 2m, 0m, 2m, null, null, InstantDiscountType.None, 0m, null)],
            CalculationVersion: 1, IssuedByUserId: obsActor.User);
        var legacyHash = OfflineSaleSyncIdempotencyHasher.ComputeHash(obsActor.Shop, "legacy-dev", legacyCmd);
        var env = OfflineSubmission.Record(
            obsActor.Shop, "legacy-dev", legacyCmd.ClientSaleId, legacyCmd.InvoiceNumber, legacyHash,
            OfflineSubmissionPayload.Serialize(legacyCmd), legacyCmd.SoldAt, start.AddDays(-3),
            OfflineSubmissionSource.Sync, obsActor.User, obsActor.User, obsActor.User, legacyLease.Id, null);
        db.OfflineSubmissions.Add(env);
        var issue = ReconciliationIssue.Create(
            obsActor.Shop, null, legacyCmd.ClientSaleId, "legacy-dev", ReconciliationIssueType.LicenseHistoryReview,
            "OfflineLicenceHistory.EvidenceMissing", "The original offline licence evidence requires review.",
            obsActor.User, invoiceNumber: legacyCmd.InvoiceNumber, offlineSubmissionId: env.Id);
        db.ReconciliationIssues.Add(issue);
        return issue;
    }

    private async Task VerifyEscalationAfterRenewalAsync(
        DateTimeOffset end,
        HttpClient obsClient,
        Actor obsActor,
        Guid legacyHoldId)
    {
        var obsDetail = await GetCaseDetailAsync(obsClient, legacyHoldId);
        Assert.Equal(["Escalate"], obsDetail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        // Renew the shop later (new term covering [end+1d, end+30d]) — still cannot prove the earlier gap!
        _clock.Now = end.AddDays(2);
        await ApplyAsync(obsActor.Binding, end.AddDays(30), revision: 2);
        await EnforceAsync(obsActor.Shop);
        var afterRenewal = await GetCaseDetailAsync(obsClient, legacyHoldId);
        Assert.Equal(["Escalate"], afterRenewal.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        using (var postRenewal = await obsClient.PostAsJsonAsync($"/api/offline-reconciliation/{legacyHoldId:D}/resolve", new
        {
            operationId = Guid.NewGuid().ToString("N"),
            expectedVersion = afterRenewal.GetProperty("version").GetUInt32(),
            action = "RetryHistoricalLease",
            reason = "Renewal cannot prove old gap",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, postRenewal.StatusCode);
        }
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Restored_original_proof_retries_once_in_original_open_period()
#pragma warning restore CA1506
    {
        var start = At("2027-01-31T12:00:00Z");
        var end = start.AddHours(1);
        var keyUnavailable = false;
        using var host = CreateHost(configure: services =>
        {
            services.RemoveAll<IOfflineLicenceEvidenceStore>();
            services.AddScoped<IOfflineLicenceEvidenceStore>(provider => new ToggleKeyEvidenceStore(
                new OfflineLicenceEvidenceStore(provider.GetRequiredService<ApplicationDbContext>()),
                () => Volatile.Read(ref keyUnavailable)));
        });
        await host.InitializeAsync();
        using var owner1 = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(owner1, start, end);
        using var owner2 = await CreateSecondSessionClientAsync(host, actor, start.AddDays(400));

        var sale = await BuildIssuedInvoiceAsync(owner1, actor, start, end, "valid");

        // Hide archived verification key temporarily before first sync (permit/grant rows stay intact & match at receipt!).
        Volatile.Write(ref keyUnavailable, true);
        _clock.Now = At("2027-02-01T12:00:00Z"); // Past ordinary expiry and into next month.
        var held = await SyncInvoiceAsync(owner1, sale);
        Assert.Equal("NeedsReview", held.GetProperty("status").GetString());
        Assert.Equal("OfflineLicenceHistory.EvidenceInvalid", held.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = held.GetProperty("reviewCaseId").GetGuid();

        // Read the real receipt and BOTH captured IDs BEFORE restoring key access.
        Guid capturedPermitId;
        Guid capturedGrantId;
        string expectedHash;
        await using (var db = Open(Migrator))
        {
            var receipt = await db.OfflineSubmissions.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            Assert.NotNull(receipt.LicencePermitId);
            Assert.NotNull(receipt.LicenceGrantId);
            capturedPermitId = receipt.LicencePermitId!.Value;
            capturedGrantId = receipt.LicenceGrantId!.Value;
            expectedHash = receipt.PayloadHash;
            Assert.False(await db.Sales.AnyAsync(x => x.ShopId == actor.Shop, Ct));
        }

        await VerifyUnavailableKeyAsync(owner1, caseId, capturedPermitId, capturedGrantId);

        // Restore access to the archived verification key -> RetryHistoricalLease now appears!
        Volatile.Write(ref keyUnavailable, false);
        var detailReady = await GetCaseDetailAsync(owner1, caseId);
        Assert.Equal(["RetryHistoricalLease", "Escalate"],
            detailReady.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.True(detailReady.GetProperty("licenceHistory").GetProperty("retryEligible").GetBoolean());
        var readyVersion = detailReady.GetProperty("version").GetUInt32();

        await VerifyClosedPeriodRefusalAsync(owner1, caseId, readyVersion);

        // 2. Withdraw proof after GET -> direct POST refused, case stays open.
        Volatile.Write(ref keyUnavailable, true);
        using (var withdrawnRetry = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = "retry-after-withdraw",
            expectedVersion = readyVersion,
            action = "RetryHistoricalLease",
            reason = "Key withdrawn after GET",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, withdrawnRetry.StatusCode);
            Assert.Contains(
                "Reconciliation.ActionNotAllowed",
                await withdrawnRetry.Content.ReadAsStringAsync(Ct),
                StringComparison.Ordinal);
        }
        Volatile.Write(ref keyUnavailable, false);

        await VerifyStaleAndConcurrentRetriesAsync(owner1, owner2, caseId, readyVersion);

        await VerifyRetryPersistenceAsync(actor, sale, caseId, capturedPermitId, capturedGrantId, expectedHash);
    }
}
