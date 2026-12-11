using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace BarcodeAPI.Api.Tests;

public sealed class RawSqlJustificationGuardTests
{
    private static SourceSqlGuard CreateSut() => new();

    [Fact]
    public void EveryRemainingSqlSite_IsJustifiedAndMatchesExactRatchet()
    {
        var root = FindRoot();
        var sourceRoot = Path.Combine(root, "src/backend/barcode-master-api");
        var sources = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(sourceRoot, path).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "Migrations" or "bin" or "obj" or "Generated"))
            .Select(path => (Path: Path.GetRelativePath(sourceRoot, path).Replace('\\', '/'), Text: File.ReadAllText(path)));
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var violations = new List<string>();
        foreach (var source in sources)
        {
            foreach (var site in CreateSut().Scan(source.Text))
            {
                var key = source.Path + "::" + site.Member;
                counts[key] = counts.GetValueOrDefault(key) + 1;
                violations.AddRange(site.Violations.Select(reason => $"{key}:{site.Line}: {reason}"));
            }
        }

        Assert.Empty(violations);
        var expected = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["BarcodeAPI.Infrastructure/Repositories/ProductRepository.cs::AddBatchAsync"] = 1,
        };
        Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal), counts.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("await db.ExecuteSqlAsync($\"SELECT {value}\");")]
    [InlineData("db.FromSqlRaw(\"SELECT 1\");")]
    [InlineData("db.SqlQuery<int>($\"SELECT 1\");")]
    [InlineData("using var command = new NpgsqlCommand(\"SELECT 1\");")]
    [InlineData("var command = connection.CreateCommand();")]
    [InlineData("NpgsqlCommand command = new(\"SELECT 1\");")]
    [InlineData("command.CommandText = \"SELECT 1\";")]
    [InlineData("await connection.QueryAsync<int>(\"SELECT 1\");")]
    [InlineData("await connection.ExecuteAsync(\"SELECT 1\");")]
    public void SqlForms_RequireJustification(string statement)
    {
        var site = Assert.Single(CreateSut().Scan($"class C {{ async Task Run() {{ {statement} }} }}"));

        Assert.Contains("Missing Raw SQL reason with at least 20 explanation characters.", site.Violations);
    }

    [Fact]
    public void OrdinaryCommentsAndSqlLookingStrings_AreNotSqlSites()
    {
        var sites = CreateSut().Scan("""
            class C
            {
                void Run()
                {
                    // db.ExecuteSqlRaw("DELETE");
                    var example = "new NpgsqlCommand and CommandText and QueryAsync()";
                }
            }
            """);

        Assert.Empty(sites);
    }

    [Fact]
    public void StatementAndMethodJustifications_AreAccepted()
    {
        var sites = CreateSut().Scan("""
            class C
            {
                // Raw SQL reason: PostgreSQL atomic batch import requires a single UNNEST statement.
                async Task Write()
                {
                    await db.ExecuteSqlAsync($"INSERT {value}");
                }
                async Task Probe()
                {
                    // Raw SQL reason: A constant readiness probe avoids accessing application tables.
                    await db.ExecuteSqlRawAsync("SELECT 1");
                }
            }
            """);

        Assert.Equal(2, sites.Count);
        Assert.All(sites, site => Assert.Empty(site.Violations));
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("\"SELECT \" + value")]
    [InlineData("$\"SELECT {value}\"")]
    public void RawMethods_RefuseDynamicSqlDespiteOrdinaryJustification(string argument)
    {
        var sites = CreateSut().Scan($$"""
            class C
            {
                // Raw SQL reason: A PostgreSQL batch import needs a single atomic statement.
                async Task Run() { await db.ExecuteSqlRawAsync({{argument}}); }
            }
            """);

        Assert.Contains(
            "Raw method SQL must be a literal or carry an explicit Dynamic SQL justification.",
            Assert.Single(sites).Violations);
    }

    [Fact]
    public void RemovedAndAdditionalSites_ProduceDifferentExactRatchetCounts()
    {
        const string sql = "class C { void Run() { db.FromSqlRaw(\"SELECT 1\"); db.FromSqlRaw(\"SELECT 2\"); } }";

        Assert.Equal(2, CreateSut().Scan(sql).Count);
        Assert.Empty(CreateSut().Scan("class C { void Run() {} }"));
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Intelibill.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed record SqlSite(string Member, int Line, IReadOnlyList<string> Violations);

    private sealed class SourceSqlGuard
    {
        internal List<SqlSite> Scan(string text)
        {
            var sites = new List<SqlSite>();
            var root = CSharpSyntaxTree.ParseText(text).GetRoot();
            foreach (var node in root.DescendantNodes().Where(IsSqlSite))
            {
                var statement = node.AncestorsAndSelf().OfType<StatementSyntax>().FirstOrDefault();
                var method = node.Ancestors().OfType<MemberDeclarationSyntax>()
                    .FirstOrDefault(member => member is BaseMethodDeclarationSyntax or PropertyDeclarationSyntax);
                var comments = Justifications(node.GetLeadingTrivia())
                    .Concat(Justifications(statement?.GetLeadingTrivia() ?? default))
                    .Concat(Justifications(method?.GetLeadingTrivia() ?? default)).ToArray();
                var violations = new List<string>();
                if (!comments.Any(reason => reason.Length >= 20))
                {
                    violations.Add("Missing Raw SQL reason with at least 20 explanation characters.");
                }

                if (IsDynamicRawCall(node) && !comments.Any(reason => reason.StartsWith("Dynamic SQL:", StringComparison.Ordinal)))
                {
                    violations.Add("Raw method SQL must be a literal or carry an explicit Dynamic SQL justification.");
                }

                sites.Add(new SqlSite(MemberName(method), node.GetLocation().GetLineSpan().StartLinePosition.Line + 1, violations));
            }
            return sites;
        }

        private static IEnumerable<string> Justifications(SyntaxTriviaList trivia) => trivia
            .Where(item => item.IsKind(SyntaxKind.SingleLineCommentTrivia))
            .Select(item => item.ToString().Trim())
            .Where(comment => comment.StartsWith("// Raw SQL reason:", StringComparison.Ordinal))
            .Select(comment => comment["// Raw SQL reason:".Length..].Trim());

        private static string MemberName(MemberDeclarationSyntax? member) => member switch
        {
            MethodDeclarationSyntax method => method.Identifier.ValueText,
            ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            _ => "<initializer>",
        };

        private static bool IsSqlSite(SyntaxNode node) => node switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => IsSqlMethod(member.Name.Identifier.ValueText),
            ObjectCreationExpressionSyntax creation => creation.Type.ToString().Split('.').Last() == "NpgsqlCommand",
            ImplicitObjectCreationExpressionSyntax creation => creation.Ancestors().OfType<VariableDeclarationSyntax>()
                .FirstOrDefault()?.Type.ToString().Split('.').Last() == "NpgsqlCommand",
            AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CommandText" } } => true,
            _ => false,
        };

        private static bool IsSqlMethod(string name) => name.StartsWith("ExecuteSql", StringComparison.Ordinal)
            || name.StartsWith("FromSql", StringComparison.Ordinal)
            || name.StartsWith("SqlQuery", StringComparison.Ordinal)
            || name.StartsWith("Query", StringComparison.Ordinal)
            || name is "CreateCommand" or "Execute" or "ExecuteAsync" or "ExecuteReader" or "ExecuteReaderAsync"
                or "ExecuteScalar" or "ExecuteScalarAsync" or "ExecuteNonQuery" or "ExecuteNonQueryAsync";

        private static bool IsDynamicRawCall(SyntaxNode node) => node is InvocationExpressionSyntax
        {
            Expression: MemberAccessExpressionSyntax member,
            ArgumentList.Arguments: var arguments,
        }
            && member.Name.Identifier.ValueText.Contains("Raw", StringComparison.Ordinal)
            && arguments.Count > 0
            && arguments[0].Expression is not LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression };
    }
}
