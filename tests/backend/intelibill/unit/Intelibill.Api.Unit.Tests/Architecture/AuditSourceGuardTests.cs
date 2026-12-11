using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Intelibill.Api.Unit.Tests.Architecture;

/// <summary>
/// Source-level guards for the merchant audit trail:
/// 1. Every HTTP action that reaches a <c>File(...)</c> invocation (directly or through a same-class
///    helper call or method-group reference) must carry <c>[AuditedRead]</c> or <c>[NotAuditedRead]</c>.
/// 2. Only <c>AuditOutboxRepository</c> may delete rows from <c>audit_outbox</c>.
/// </summary>
public sealed partial class AuditSourceGuardTests
{
    private static readonly HashSet<string> HttpMethodAttributes =
    [
        with(StringComparer.Ordinal),
        "HttpGet", "HttpGetAttribute",
        "HttpPost", "HttpPostAttribute",
        "HttpPut", "HttpPutAttribute",
        "HttpPatch", "HttpPatchAttribute",
        "HttpDelete", "HttpDeleteAttribute",
    ];

    [Fact]
    public void EveryHttpActionReachingFileInvocation_HasAuditedOrNotAuditedReadAttribute()
    {
        var controllersDir = Path.Combine(FindRepoRoot(), "src/backend/intelibill/Intelibill.Api/Controllers");
        var sourceFiles = Directory.GetFiles(controllersDir, "*.cs", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(sourceFiles);

        var sources = sourceFiles
            .Select(path => (Path: path, Content: File.ReadAllText(path)))
            .ToArray();

        var findings = FindUnmarkedFileActions(sources);

        Assert.True(
            findings.Count == 0,
            "Every HTTP action that reaches a File(...) invocation must carry [AuditedRead] or [NotAuditedRead]:\n"
            + string.Join("\n", findings));
    }

    [Fact]
    public void FileSourceGuard_CatchesUnmarkedDirectAndHelperActionsAndIgnoresMethodsMerelyNamedFile()
    {
        const string sample = """
            using Microsoft.AspNetCore.Mvc;
            using Intelibill.Api.Filters.Audit;

            public sealed class SampleController : ControllerBase
            {
                [HttpPost("submit")]
                public IActionResult File() => Ok();

                [HttpGet("direct-unmarked")]
                public IActionResult DirectUnmarked() => File(Array.Empty<byte>(), "text/plain");

                [HttpGet("helper-unmarked")]
                public IActionResult HelperUnmarked() => Run(BuildFile);

                [HttpGet("helper-marked")]
                [AuditedRead("Export.Downloaded", "Export")]
                public IActionResult HelperMarked() => Run(BuildFile);

                private IActionResult BuildFile() => File(Array.Empty<byte>(), "text/plain");
                private IActionResult Run(Func<IActionResult> f) => f();
            }
            """;

        var findings = FindUnmarkedFileActions([("SampleController.cs", sample)]);

        Assert.Equal(2, findings.Count);
        Assert.Contains(findings, f => f.Contains("SampleController.DirectUnmarked", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.Contains("SampleController.HelperUnmarked", StringComparison.Ordinal));
        Assert.DoesNotContain(findings, f => f.Contains("SampleController.File", StringComparison.Ordinal));
        Assert.DoesNotContain(findings, f => f.Contains("SampleController.HelperMarked", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyAuditOutboxRepository_DeletesFromAuditOutbox()
    {
        var merchantSrc = Path.Combine(FindRepoRoot(), "src/backend/intelibill");
        var sourceFiles = EnumerateMerchantSources(merchantSrc);

        var offenders = new List<string>();
        foreach (var path in sourceFiles)
        {
            if (path.EndsWith("AuditOutboxRepository.cs", StringComparison.Ordinal)
                && !path.EndsWith("IdentityAuditOutboxRepository.cs", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(path);
            var scrubbedIdentityTable = text.Replace("identity_audit_outbox", string.Empty, StringComparison.OrdinalIgnoreCase);
            var deletesTableSql = scrubbedIdentityTable.Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase)
                && scrubbedIdentityTable.Contains("audit_outbox", StringComparison.OrdinalIgnoreCase);
            var deletesDbSet = text.Contains("AuditOutboxEntries", StringComparison.Ordinal)
                && !text.Contains("IdentityAuditOutboxEntries", StringComparison.Ordinal)
                && (text.Contains("ExecuteDelete", StringComparison.Ordinal)
                    || text.Contains(".Remove(", StringComparison.Ordinal)
                    || text.Contains(".RemoveRange(", StringComparison.Ordinal));

            if (deletesTableSql || deletesDbSet)
            {
                offenders.Add(Path.GetRelativePath(merchantSrc, path));
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void OnlyIdentityAuditOutboxRepository_DeletesFromIdentityAuditOutbox()
    {
        var merchantSrc = Path.Combine(FindRepoRoot(), "src/backend/intelibill");
        var sourceFiles = EnumerateMerchantSources(merchantSrc);

        var offenders = new List<string>();
        foreach (var path in sourceFiles)
        {
            if (path.EndsWith("IdentityAuditOutboxRepository.cs", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(path);
            var deletesTableSql = text.Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase)
                && text.Contains("identity_audit_outbox", StringComparison.OrdinalIgnoreCase);
            var deletesDbSet = text.Contains("IdentityAuditOutboxEntries", StringComparison.Ordinal)
                && (text.Contains("ExecuteDelete", StringComparison.Ordinal)
                    || text.Contains(".Remove(", StringComparison.Ordinal)
                    || text.Contains(".RemoveRange(", StringComparison.Ordinal));

            if (deletesTableSql || deletesDbSet)
            {
                offenders.Add(Path.GetRelativePath(merchantSrc, path));
            }
        }

        Assert.Empty(offenders);
    }

    private static string[] EnumerateMerchantSources(string merchantSrc)
    {
        var migrationsDir = $"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}";
        var objDir = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        var binDir = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
        return Directory.GetFiles(merchantSrc, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(migrationsDir, StringComparison.Ordinal))
            .Where(path => !path.Contains(objDir, StringComparison.Ordinal))
            .Where(path => !path.Contains(binDir, StringComparison.Ordinal))
            .ToArray();
    }

    private static List<string> FindUnmarkedFileActions(IReadOnlyList<(string Path, string Content)> sources)
    {
        var methodsByClass = new Dictionary<string, List<MethodDeclarationSyntax>>(StringComparer.Ordinal);

        foreach (var (_, content) in sources)
        {
            var root = CSharpSyntaxTree.ParseText(content).GetCompilationUnitRoot();
            foreach (var classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var className = classDecl.Identifier.Text;
                if (!methodsByClass.TryGetValue(className, out var list))
                {
                    list = [];
                    methodsByClass[className] = list;
                }

                list.AddRange(classDecl.Members.OfType<MethodDeclarationSyntax>());
            }
        }

        var findings = new List<string>();
        foreach (var (className, methods) in methodsByClass.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var reachesFile = ResolveMethodsReachingFileInvocation(methods);
            foreach (var method in methods)
            {
                if (!IsHttpAction(method) || !reachesFile.Contains(method))
                {
                    continue;
                }

                var hasAudited = HasAttribute(method, "AuditedRead");
                var hasNotAudited = HasAttribute(method, "NotAuditedRead");

                if (hasAudited == hasNotAudited)
                {
                    findings.Add($"{className}.{method.Identifier.Text}");
                }
            }
        }

        return findings;
    }

    private static HashSet<MethodDeclarationSyntax> ResolveMethodsReachingFileInvocation(
        IReadOnlyList<MethodDeclarationSyntax> methods)
    {
        var byName = methods.GroupBy(m => m.Identifier.Text, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var reachesFile = new HashSet<MethodDeclarationSyntax>();
        foreach (var method in methods)
        {
            if (InvokesControllerFile(method))
            {
                reachesFile.Add(method);
            }
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var method in methods)
            {
                if (reachesFile.Contains(method))
                {
                    continue;
                }

                if (ReferencesAnyMethod(method, byName, reachesFile))
                {
                    reachesFile.Add(method);
                    changed = true;
                }
            }
        }

        return reachesFile;
    }

    private static bool InvokesControllerFile(MethodDeclarationSyntax method)
    {
        foreach (var invocation in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (invocation.Expression is IdentifierNameSyntax { Identifier.Text: "File" })
            {
                return true;
            }

            if (invocation.Expression is MemberAccessExpressionSyntax
                {
                    Expression: ThisExpressionSyntax or BaseExpressionSyntax,
                    Name.Identifier.Text: "File",
                })
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReferencesAnyMethod(
        MethodDeclarationSyntax caller,
        Dictionary<string, List<MethodDeclarationSyntax>> sameClassMethods,
        HashSet<MethodDeclarationSyntax> targets)
    {
        foreach (var invocation in caller.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = invocation.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var member } => member.Identifier.Text,
                _ => null,
            };

            if (name is not null
                && sameClassMethods.TryGetValue(name, out var candidates)
                && candidates.Any(targets.Contains))
            {
                return true;
            }
        }

        // Method-group arguments, e.g. result.ToActionResult(Download) or result.ToActionResult(StreamFile).
        foreach (var argument in caller.DescendantNodes().OfType<ArgumentSyntax>())
        {
            var name = argument.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var member } => member.Identifier.Text,
                _ => null,
            };

            if (name is not null
                && sameClassMethods.TryGetValue(name, out var candidates)
                && candidates.Any(targets.Contains))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsHttpAction(MethodDeclarationSyntax method) =>
        method.AttributeLists
            .SelectMany(list => list.Attributes)
            .Any(attr => HttpMethodAttributes.Contains(ExtractAttributeName(attr)));

    private static bool HasAttribute(MethodDeclarationSyntax method, string shortName) =>
        method.AttributeLists
            .SelectMany(list => list.Attributes)
            .Any(attr =>
            {
                var name = ExtractAttributeName(attr);
                return string.Equals(name, shortName, StringComparison.Ordinal)
                    || string.Equals(name, shortName + "Attribute", StringComparison.Ordinal);
            });

    private static string ExtractAttributeName(AttributeSyntax attribute) =>
        attribute.Name switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
            _ => attribute.Name.ToString(),
        };

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
