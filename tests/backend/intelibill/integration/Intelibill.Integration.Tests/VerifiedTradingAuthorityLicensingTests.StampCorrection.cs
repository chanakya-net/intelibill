using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

/// <summary>
/// A head never moves to an earlier verification stamp, except to correct a saved stamp that postdates its own
/// signature, and only through the shop's original, untransferred binding.
/// </summary>
public sealed partial class VerifiedTradingAuthorityLicensingTests
{
    [Fact]
    public async Task Earlier_stamp_corrects_only_a_head_stamped_after_its_signature()
    {
        var binding = await SeedAsync();
        var signedAt = _clock.Now;
        var postdated = signedAt.AddDays(1);
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, binding, postdated, postdated, VerifiedAt.AddDays(10));
        }

        _clock.Now = signedAt.AddMinutes(1);
        var corrected = _clock.Now;
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, binding, corrected, corrected, VerifiedAt.AddDays(10), shopRevision: 2, accountRevision: 2);
        }

        var correctedProof = await ReadProofAsync(binding);
        Assert.Equal((corrected, corrected), (correctedProof.AccountAt, correctedProof.ShopAt));

        // The corrected head was stamped within its signing second, so nothing may move it earlier again.
        _clock.Now = corrected.AddMinutes(1);
        var earlier = Snapshot(binding, binding.AccountId, Guid.NewGuid(), binding.RequestId, 3, _clock.Now,
            corrected.AddSeconds(-30));
        await using (var db = CreateDb())
        {
            Assert.Equal(("NeedsReview", "ConflictingShopScope"), Outcome(await ApplySnapshotAsync(db, earlier)));
        }

        Assert.Equal(correctedProof, await ReadProofAsync(binding));
    }

    [Fact]
    public async Task Transferred_head_cannot_correct_an_earlier_stamp()
    {
        var binding = await SeedAsync();
        var signedAt = _clock.Now;
        var postdated = signedAt.AddDays(1);
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, binding, postdated, postdated, VerifiedAt.AddDays(10));
        }

        var sourceProof = await ReadProofAsync(binding);

        _clock.Now = signedAt.AddMinutes(1);
        var destination = Guid.NewGuid();
        var transfer = await SeedConsumedTransferAsync(binding, destination, VerifiedAt.AddDays(-1), VerifiedAt.AddDays(10));
        var successor = Snapshot(binding, destination, transfer, transfer, 2, _clock.Now, _clock.Now);
        await using (var db = CreateDb())
        {
            Assert.Equal(("NeedsReview", "ConflictingShopScope"), Outcome(await ApplySnapshotAsync(db, successor)));
        }

        Assert.Equal(sourceProof, await ReadProofAsync(binding));
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static EntitlementSnapshotV1 Snapshot(Binding binding, Guid account, Guid eventId, Guid request, long shopRevision,
        DateTimeOffset accountVerified, DateTimeOffset shopVerified) =>
#pragma warning restore IB1004
        new(1, EntitlementSnapshotsV1.PolicyVersion, eventId, account, binding.ShopId, request,
            new(shopRevision, accountVerified, "Unrestricted", null),
            new(shopRevision, shopVerified, "Active", binding.TermId, "Trial", VerifiedAt.AddDays(-1), VerifiedAt.AddDays(10),
                VerifiedAt.AddDays(10), 2, 3));

    private static (string Outcome, string Disposition) Outcome(EntitlementAcknowledgementV1 receipt) =>
        (receipt.Outcome, receipt.Disposition);

    private async Task<Guid> SeedConsumedTransferAsync(Binding binding, Guid destination, DateTimeOffset cutover,
        DateTimeOffset paidThrough)
    {
        var transfer = Guid.NewGuid();
        var command = new TransferCommandV1(1, transfer, CoverageTransferApprovalsV1.Consume, transfer, binding.AccountId,
            destination, binding.ShopId, binding.RequestId, binding.TermId, 1, new string('0', 64), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1, CoverageTransfersV1.ReviewedAllocation, cutover, paidThrough, 3, new string('0', 64), cutover);
        var body = JsonSerializer.SerializeToUtf8Bytes(command, EntitlementSnapshotsV1.Json);
        await using var owner = CreateDb(owner: true);
        await owner.Database.ExecuteSqlAsync($"""
            INSERT INTO public.merchant_transfer_decisions (event_id, transfer_id, shop_id, source_account_id,
                destination_account_id, affiliation_id, cutover_at, paid_through_at, phase, outcome, digest, command, recorded_at)
            VALUES ({transfer}, {transfer}, {binding.ShopId}, {binding.AccountId}, {destination}, {binding.RequestId},
                {cutover}, {paidThrough}, {command.Phase}, 'Consumed', {new string('0', 64)}, {body}, {_clock.Now})
            """, Ct);
        return transfer;
    }
}
