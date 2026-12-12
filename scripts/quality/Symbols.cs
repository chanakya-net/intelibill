#:property PublishAot=false

using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var input = JsonSerializer.Deserialize<Audit>(File.ReadAllText(args[0]), JsonSerializerOptions.Web)!;
foreach (var (file, findings) in input.Files)
{
    if (findings.Count == 0)
    {
        continue;
    }

    var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
    var root = tree.GetRoot();
    foreach (var issue in findings)
    {
        if (issue.Rule == "IB1002")
        {
            continue;
        }
        var line = tree.GetText().Lines[issue.Line - 1];
        var position = Math.Min(line.End, line.Start + issue.Column - 1);
        var parents = root.FindToken(position).Parent!.AncestorsAndSelf().ToArray();
        issue.Type = string.Join(".", parents.OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));
        issue.Member = string.Join(" → ", parents.Reverse().Select(Name).Where(name => name.Length > 0));
    }
}
File.WriteAllText(args[1], JsonSerializer.Serialize(input.Files, JsonSerializerOptions.Web));

static string Name(SyntaxNode node) => node switch
{
    MethodDeclarationSyntax m => m.Identifier.Text,
    LocalFunctionStatementSyntax local => local.Identifier.Text,
    ConstructorDeclarationSyntax c => c.Identifier.Text,
    DestructorDeclarationSyntax d => "~" + d.Identifier.Text,
    OperatorDeclarationSyntax op => "operator " + op.OperatorToken.Text,
    ConversionOperatorDeclarationSyntax conversion => "operator " + conversion.Type,
    PropertyDeclarationSyntax p => p.Identifier.Text,
    IndexerDeclarationSyntax => "this[]",
    AccessorDeclarationSyntax accessor => accessor.Keyword.Text,
    _ => ""
};

internal sealed record Audit(Dictionary<string, List<Finding>> Files);
internal sealed record Finding(string Rule, int Line, int Column, string Message, string Severity, bool Suppressed)
{
    public string Type { get; set; } = "";
    public string Member { get; set; } = "";
}
