using Intelibill.Testing.Persistence;

namespace Intelibill.Api.Unit.Tests.Architecture;

public sealed class RawSqlJustificationGuardTests
{
    [Fact]
    public void EverySqlSite_IsJustifiedAndMatchesExactRatchet() => RawSqlGovernance.Verify(
        "intelibill", "tests/backend/intelibill/unit/Intelibill.Api.Unit.Tests/Architecture/raw-sql-sites.txt");

    [Fact]
    public void SharedSqlSites_AreJustifiedAndMatchExactRatchet() => RawSqlGovernance.Verify(
        "shared", "tests/backend/shared/raw-sql-sites.txt");
}
