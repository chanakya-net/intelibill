using Intelibill.Testing.Persistence;

namespace Intelibill.Licensing.Api.Unit.Tests.Architecture;

public sealed class RawSqlJustificationGuardTests
{
    [Fact]
    public void EverySqlSite_IsJustifiedAndMatchesExactRatchet() => RawSqlGovernance.Verify(
        "licensing", "tests/backend/licensing/unit/Intelibill.Licensing.Api.Unit.Tests/Architecture/raw-sql-sites.txt");
}
