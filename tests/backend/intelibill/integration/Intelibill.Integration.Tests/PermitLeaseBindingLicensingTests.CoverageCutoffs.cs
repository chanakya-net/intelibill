using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

/// <summary>
/// An offline permit never runs past the instant its grant's coverage leaves the binding: a prepared coverage
/// transfer, or a coverage exception cutoff on the term the grant was captured under.
/// </summary>
public sealed partial class PermitLeaseBindingLicensingTests
{
    private static readonly string ZeroDigest = new('0', 64);

    [Theory]
    [InlineData("exception")]
    [InlineData("transfer")]
    public async Task Permit_is_refused_when_it_would_outlast_a_coverage_cutoff(string cutoffKind)
    {
        var verified = At("2026-11-20T12:00:00Z");
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var actor = await OpenShopAsync(client, verified, verified.AddDays(30));

        _clock.Now = verified.AddHours(1);
        var lease = await ReserveHttpAsync(client);
        var leaseId = lease.GetProperty("leaseId").GetGuid();
        var grantId = RequireLicenceEvidence(lease).GetProperty("grantId").GetGuid();
        // A head the licence fence does not shorten for these cutoffs: a later term, or a basis other than Paid.
        if (cutoffKind == "exception")
        {
            await ApplyAsync(actor.Binding, verified.AddDays(30), revision: 2, term: Guid.NewGuid());
        }
        else
        {
            await ApplyAsync(actor.Binding, verified.AddDays(30), revision: 2, basis: "Trial");
        }

        var cutoffAt = _clock.Now.AddMinutes(30);
        var before = (await StreamSnapshotHttpAsync(client, BoundStreamUrl(leaseId, grantId, Device)))
            .RequirePermitImmediatelyBeforeComplete();
        Assert.Equal("issued", before.GetProperty("status").GetString());
        Assert.True(before.GetProperty("validUntil").GetDateTimeOffset() > cutoffAt);

        if (cutoffKind == "exception")
        {
            await SeedExceptionCutoffAsync(actor.Binding, cutoffAt);
        }
        else
        {
            await SeedPreparedTransferAsync(actor.Binding, cutoffAt);
        }

        _clock.Now = _clock.Now.AddMinutes(1);
        var evidence = await EvidenceAsync(actor.Shop);
        var refused = (await StreamSnapshotHttpAsync(client, BoundStreamUrl(leaseId, grantId, Device)))
            .RequirePermitImmediatelyBeforeComplete();

        Assert.Equal(("refused", "OfflinePermit.CoverageCutoff"),
            (refused.GetProperty("status").GetString(), refused.GetProperty("refusalCode").GetString()));
        Assert.Equal(evidence, await EvidenceAsync(actor.Shop));
    }

    // The grant was captured under the binding's original term; the cutoff ends that term for this shop.
    private async Task SeedExceptionCutoffAsync(Binding binding, DateTimeOffset cutoffAt)
    {
        await using var db = Open(Migrator);
        var incoming = Shop.Create("PermitLeaseBinding incoming", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        db.Add(incoming);
        await db.SaveChangesAsync(Ct);
        var exception = Guid.NewGuid();
        var decision = Guid.NewGuid();
        var now = _clock.Now;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.merchant_coverage_exception_decisions (event_id, exception_id, approval_id, generation, phase,
                account_id, term_id, outgoing_shop_id, outgoing_affiliation_id, incoming_shop_id, incoming_affiliation_id,
                requested_early_start_at, paid_cutover_at, normal_renewal_at, overlap_disposition, member_allowance,
                expires_at, digest, permit_count, permit_digest, fence_hash, outcome, command, assertion, public_key,
                recorded_at)
            VALUES ({decision}, {exception}, {Guid.NewGuid()}, 1, 'CoverageExceptionConsume', {binding.Account},
                {binding.Term}, {binding.Shop}, {binding.Request}, {incoming.Id}, {Guid.NewGuid()}, {now}, {cutoffAt},
                {cutoffAt.AddDays(1)}, 'CourtesyBridge', 3, {cutoffAt}, {ZeroDigest}, 0, {ZeroDigest}, {ZeroDigest},
                'Consumed', {new byte[] { 1 }}, 'fixture-assertion', 'fixture-key', {now})
            """, Ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.merchant_coverage_exception_cutoffs (exception_id, generation, account_id, term_id, shop_id,
                affiliation_request_id, cutoff_at, decision_event_id, recorded_at)
            VALUES ({exception}, 1, {binding.Account}, {binding.Term}, {binding.Shop}, {binding.Request}, {cutoffAt},
                {decision}, {now})
            """, Ct);
    }

    private async Task SeedPreparedTransferAsync(Binding binding, DateTimeOffset cutoverAt)
    {
        await using var db = Open(Migrator);
        var transfer = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.merchant_transfer_decisions (event_id, transfer_id, shop_id, source_account_id,
                destination_account_id, affiliation_id, cutover_at, paid_through_at, phase, outcome, digest, command,
                recorded_at)
            VALUES ({transfer}, {transfer}, {binding.Shop}, {binding.Account}, {Guid.NewGuid()}, {binding.Request},
                {cutoverAt}, {cutoverAt.AddDays(1)}, 'TransferPrepare', 'Prepared', {ZeroDigest}, {new byte[] { 1 }},
                {_clock.Now})
            """, Ct);
    }
}
