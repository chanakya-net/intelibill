using Intelibill.Testing.Persistence;
using Xunit;

namespace Intelibill.Testing.Persistence;

public sealed class RawSqlGovernanceTests
{
    [Theory]
    [InlineData("db.Database.ExecuteSqlAsync($\"SELECT {value}\");")]
    [InlineData("db.Database.FromSqlRaw(\"SELECT 1\");")]
    [InlineData("db.Database.SqlQuery<int>($\"SELECT 1\");")]
    [InlineData("using var c = new NpgsqlCommand(\"SELECT 1\");")]
    [InlineData("var c = connection.CreateCommand();")]
    [InlineData("NpgsqlCommand c = new(\"SELECT 1\");")]
    [InlineData("var c = new NpgsqlBatchCommand(\"SELECT 1\");")]
    [InlineData("NpgsqlBatchCommand c = new(\"SELECT 1\");")]
    [InlineData("SqlQuery<int>(sql);")]
    [InlineData("ExecuteSqlRaw(\"SELECT 1\");")]
    [InlineData("command.CommandText = \"SELECT 1\";")]
    [InlineData("connection.QueryAsync<int>(sql);")]
    [InlineData("connection.ExecuteAsync(sql);")]
    public void EverySqlFormRequiresAnExplicitReason(string statement)
    {
        var sites = Scan("class C { void Run() { " + statement + " } }");
        Assert.Contains("Missing Raw SQL reason with at least 20 explanation characters.", Assert.Single(sites).Violations);
    }

    [Fact]
    public void DapperAliasesCannotBypassSqlDetection()
    {
        var sites = Scan("using Dapper; class C { void Run() { cn.QueryAsync<int>(sql); } }");
        Assert.Single(sites);
    }

    [Fact]
    public void ApplicationQueryMethodsAndSqlInsideStringsAreNotSites()
    {
        var sites = Scan("class C { void Run() { store.QueryItems(request); var text = \"db.SqlQuery(sql)\"; } }");
        Assert.Empty(sites);
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("\"SELECT \" + value")]
    [InlineData("$\"SELECT {value}\"")]
    public void AReasonAloneDoesNotPermitDynamicRawArguments(string argument)
    {
        var sites = Scan("class C { // Raw SQL reason: PostgreSQL needs a documented persistence primitive.\n"
            + "void Run() { db.ExecuteSqlRaw(" + argument + "); } }");
        Assert.Contains("Raw method SQL must be a literal or carry an explicit Dynamic SQL justification.",
            Assert.Single(sites).Violations);
    }

    [Fact]
    public void ExactCountsIncludeMultipleStatementsInOneMember()
    {
        var sites = Scan("class C { void Run() { db.ExecuteSqlRaw(\"SELECT 1\"); db.ExecuteSqlRaw(\"SELECT 2\"); } }");
        Assert.Equal(2, sites.Count);
        Assert.All(sites, site => Assert.Equal("Run", site.Member));
    }

    private static List<RawSqlGovernance.SqlSite> Scan(string text) => RawSqlGovernance.SourceSqlGuard.Scan(text);
}
