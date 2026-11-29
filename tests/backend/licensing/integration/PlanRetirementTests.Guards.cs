using System.Net;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class PlanRetirementTests
{
    [Fact]
    public async Task RetirementEvidence_MatchesTheVersionAndIsRetainedByTheDatabase()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, CataloguePublicationTests.LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;
        var (plan, version, _, _) = await PublishedPlanAsync(manager);
        Assert.Equal(1L, await fixture.ScalarAsync(PublicationMatchesVersion(version)));

        using var retired = await RetireAsync(manager, plan, version, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, retired.StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync(RetirementMatchesVersion(version)));
        await AssertGuardAsync(fixture, "DELETE FROM catalogue_retirements");
        await AssertGuardAsync(fixture, "UPDATE catalogue_retirements SET reason = 'Rewritten'");
        await AssertGuardAsync(fixture, "DELETE FROM withdrawn_catalogue_offers");
        await AssertGuardAsync(fixture, "TRUNCATE withdrawn_catalogue_offers");
        await AssertOneRetirementAsync(fixture);
        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.Runtime,
            "SELECT count(*) FROM catalogue_retirements"));
        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.Runtime,
            "SELECT count(*) FROM withdrawn_catalogue_offers"));
    }

    /// <summary>The published version, its preparation, its confirmation and its public offer agree.</summary>
    private static string PublicationMatchesVersion(Guid version) => $"""
        SELECT count(*) FROM plan_versions v
        JOIN catalogue_publications c ON c.version_id = v.id
        JOIN catalogue_preparations p USING (admin_id, operation_key)
        JOIN published_catalogue_offers o ON o.version_id = v.id
        JOIN trial_policy_versions t ON t.id = p.trial_policy_version_id
        WHERE v.id = '{version}' AND v.status = 2 AND v.source <> 0 AND p.version_id = v.id AND p.plan_id = v.plan_id
            AND v.revision = p.expected_version + 1 AND c.admin_id = v.updated_by_admin_id AND c.published_at = v.updated_at
            AND t.status = 2 AND t.source = v.source
        """;

    /// <summary>The retired version, its retirement and the withdrawal of its public offer agree.</summary>
    private static string RetirementMatchesVersion(Guid version) => $"""
        SELECT count(*) FROM plan_versions v
        JOIN catalogue_publications c ON c.version_id = v.id
        JOIN catalogue_retirements r ON r.version_id = v.id
        JOIN withdrawn_catalogue_offers w ON w.version_id = v.id
        WHERE v.id = '{version}' AND v.status = 3 AND r.plan_id = v.plan_id AND v.revision - 1 = r.expected_version
            AND v.updated_by_admin_id = r.admin_id AND v.updated_at = r.retired_at AND c.published_at <= r.retired_at
        """;

    private static async Task AssertGuardAsync(CatalogueAdminFixture fixture, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => fixture.ExecuteAsync(sql));
        Assert.Equal("55000", refused.SqlState);
    }
}
