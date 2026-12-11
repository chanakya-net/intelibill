using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Intelibill.Testing.Persistence;

internal static class RawSqlGovernance
{
    internal static void Verify(string sourceArea, string manifestPath)
    {
        var root = FindRoot();
        var sourceRoot = Path.Combine(root, "src/backend", sourceArea);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var violations = new List<string>();
        foreach (var path in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, path).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj" or "Migrations" or "Generated"))
            {
                continue;
            }

            foreach (var site in SourceSqlGuard.Scan(File.ReadAllText(path)))
            {
                var key = relative + "::" + site.Member;
                counts[key] = counts.GetValueOrDefault(key) + 1;
                violations.AddRange(site.Violations.Select(reason => $"{key}:{site.Line}: {reason}"));
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
        var expected = File.ReadAllLines(Path.Combine(root, manifestPath))
            .Where(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))
            .Order(StringComparer.Ordinal).ToArray();
        var actual = counts.Select(pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, actual);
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

    internal sealed record SqlSite(string Member, int Line, IReadOnlyList<string> Violations);

    internal sealed class SourceSqlGuard
    {
        internal static List<SqlSite> Scan(string text)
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
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => IsSqlMethod(
                member.Name.Identifier.ValueText,
                member.Expression.ToString())
                || (HasDapperImport(node) && IsDapperVerb(member.Name.Identifier.ValueText)),
            InvocationExpressionSyntax { Expression: SimpleNameSyntax method } =>
                IsSqlMethod(method.Identifier.ValueText, "")
                    || (HasDapperImport(node) && IsDapperVerb(method.Identifier.ValueText)),
            ObjectCreationExpressionSyntax creation => creation.Type.ToString().Split(
                '.').Last() is "NpgsqlCommand" or "NpgsqlBatchCommand",
            ImplicitObjectCreationExpressionSyntax creation => creation.Ancestors().OfType<VariableDeclarationSyntax>()
                .FirstOrDefault()?.Type.ToString().Split('.').Last() is "NpgsqlCommand" or "NpgsqlBatchCommand",
            AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CommandText" } } => true,
            _ => false,
        };

        private static bool HasDapperImport(SyntaxNode node) => node.SyntaxTree.GetRoot()
            .DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Any(import => import.Name?.ToString() is "Dapper" or "Dapper.SqlMapper");

        private static bool IsDapperVerb(string name) => name.StartsWith("Query", StringComparison.Ordinal)
            || name is "Execute" or "ExecuteAsync";

        private static bool IsSqlMethod(string name, string receiver) => name.StartsWith("ExecuteSql", StringComparison.Ordinal)
            || name.StartsWith("FromSql", StringComparison.Ordinal)
            || name.StartsWith("SqlQuery", StringComparison.Ordinal)
            || name is "CreateCommand" or "ExecuteReader" or "ExecuteReaderAsync" or "ExecuteScalar" or "ExecuteScalarAsync"
                or "ExecuteNonQuery" or "ExecuteNonQueryAsync"
            || ((name.StartsWith("Query", StringComparison.Ordinal) || name is "Execute" or "ExecuteAsync")
                && (receiver.Contains("connection", StringComparison.OrdinalIgnoreCase)
                    || receiver.Contains("command", StringComparison.OrdinalIgnoreCase)));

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
