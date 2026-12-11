using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Trials;

internal sealed class TrialPolicyReader(LicensingDbContext db, ICataloguePublicationApproval approval) : ITrialPolicyReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ShopTrialPolicyV1?> ReadAsync(Guid? previewReplayId, CancellationToken ct)
    {
        if (previewReplayId is { } replay)
        {
            await db.SetLocalConfigAsync(LicensingSessionSetting.TrialPreviewReplay, replay.ToString("D"), ct);
        }
        else
        {
            // Publication/retirement take the exclusive version of the same transaction fence.
            // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
            await db.Database.ExecuteSqlRawAsync(
                    """
                                        SELECT pg_advisory_xact_lock_shared(hashtextextended('catalogue:trial', 0))
                                        """,
                    ct);
        }

        var row = await db.Set<Intelibill.Licensing.Domain.Entities.TrialPolicyVersion>()
            .AsNoTracking()
            .Where(
                persistedRow => persistedRow.Status == (Intelibill.Licensing.Domain.Entities.CatalogueVersionStatus)(2))
            .Select(
                persistedRow => new PolicyRow(
                persistedRow.Id,
                (int)persistedRow.Revision,
                (int)persistedRow.VersionNumber,
                (int)persistedRow.DurationDays,
                (int?)persistedRow.ActiveMemberCap,
                (int?)persistedRow.MaxConcurrentTrialShops,
                persistedRow.TrialTermsVersion,
                (int)persistedRow.Source))
            .SingleOrDefaultAsync(ct);
        if (row is not
            {
                DurationDays: ShopTrialsV1.DurationDays, ActiveMemberCap: > 0, MaxConcurrentTrialShops: > 0, TrialTermsVersion
            .Length: > 0, Revision: > 0
            }
                || !approval.Allows((CatalogueSource)row.Source))
        {
            return null;
        }

        var snapshot = new PublishedTrialPolicyV1(
                row.Id,
                row.VersionNumber,
                row.DurationDays,
                row.ActiveMemberCap.Value,
                row.MaxConcurrentTrialShops.Value,
                row.TrialTermsVersion,
                row.Source == (int)CatalogueSource.DevelopmentFixture);
        var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(snapshot, Json))));
        return approval.Approves(hash, row.Id, row.TrialTermsVersion) ? new ShopTrialPolicyV1(
                row.Id,
                row.Revision,
                row.TrialTermsVersion,
                snapshot.ActiveMemberCap,
                snapshot.MaxConcurrentTrialShops,
                snapshot.DevelopmentFixture) : null;
    }

    private sealed record PolicyRow(Guid Id, int Revision, int VersionNumber, int DurationDays, int? ActiveMemberCap,
        int? MaxConcurrentTrialShops, string? TrialTermsVersion, int Source);
}
