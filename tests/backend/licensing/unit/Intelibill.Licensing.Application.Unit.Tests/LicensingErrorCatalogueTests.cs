using System.Reflection;
using System.Text.RegularExpressions;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Unit.Tests;

/// <summary>
/// One code, one kind, one message, and code <c>Group.Name</c> lives at <c>Errors.Group.Name</c>. The codes below
/// already answered with more than one message before the catalogue existed. Each message is on the wire, so changing
/// one is a behaviour change: they are listed here, with every member that carries them, until such a change is made.
/// </summary>
public sealed partial class LicensingErrorCatalogueTests
{
    private static readonly Dictionary<string, (string[] Members, string Reason)> SeveralMessages = new()
    {
        ["Admin.AccessDenied"] = (
            ["Admin.AccessDenied", "Admin.InvitationAccessDenied", "Admin.CapabilityAccessDenied", "Admin.RecoveryAccessDenied"],
            "The console shows which administrator area the caller may not use."),
        ["Admin.RecentMfaRequired"] = (
            [
                "Admin.InvitationRecentMfaRequired", "Admin.DeviceSessionRecentMfaRequired",
                "Admin.CapabilityRecentMfaRequired", "Admin.RecoveryRecentMfaRequired",
            ],
            "The console names the action the administrator verifies again for."),
        ["Admin.LastRecoverableOwner"] = (
            ["Admin.CapabilityLastRecoverableOwner", "Admin.RecoveryLastRecoverableOwner"],
            "An access change and a recovery reset each say which of them would leave no recoverable owner."),
        ["Billing.CheckoutInvalid"] = (
            ["Billing.CheckoutInvalid", "Billing.CheckoutPaymentRequestInvalid"],
            "The shared checkout contract has one code for an invalid order and an invalid payment request."),
        ["Billing.PaymentUnavailable"] = (
            ["Billing.PaymentUnavailable", "Billing.PaymentStorageBusy"],
            "The shared payment contract has one code for payment not offered and payment storage busy."),
        ["BillingDocument.Invalid"] = (
            ["BillingDocument.Invalid", "BillingDocument.VersionCursorInvalid"],
            "The document list's version cursor refusal kept the upload code with its own message."),
        ["Closure.AcknowledgementRequired"] = (
            ["Closure.FinancialTreatmentRequired", "Closure.ScopeConfirmationRequired"],
            "The message names the confirmation the closure still needs."),
        ["Closure.MerchantUnavailable"] = (
            ["Closure.MerchantUnavailable", "Closure.MerchantValidationUnavailable"],
            "A delegated closure and the merchant's closure validation answer the same code in their own words."),
        ["Closure.ReviewChanged"] = (
            ["Closure.ReviewChanged", "Closure.OwnerReviewChanged"],
            "A changed scope and a missing current owner review share the merchant contract's code."),
        ["Coverage.ExceptionInvalid"] = (
            ["Coverage.ExceptionInvalid", "Coverage.ExceptionEventInvalid"],
            "The merchant's signed event is answered with a bare status, so its refusal carries no description."),
        ["Coverage.TransferInvalid"] = (
            ["Coverage.TransferInvalid", "Coverage.TransferEventInvalid"],
            "The merchant's signed event is answered with a bare status, so its refusal carries no description."),
        ["Status.AccessDenied"] = (
            ["Status.AccessDenied", "Status.DevicePermitAccessDenied"],
            "Access status and device permits name the administrator roles that may read them."),
    };

    [Fact]
    public void Every_code_has_one_kind()
    {
        var kinds = Members()
            .GroupBy(member => member.Error.Code)
            .Where(code => code.Select(member => (member.Error.Type, member.Error.NumericType)).Distinct().Count() > 1)
            .Select(code => code.Key);

        Assert.Empty(kinds);
    }

    [Fact]
    public void Every_code_has_one_message_unless_listed_with_its_reason()
    {
        var several = Members()
            .GroupBy(member => member.Error.Code)
            .Where(code => code.Select(member => member.Error.Description).Distinct().Count() > 1)
            .ToDictionary(code => code.Key, code => code.Select(member => member.Path).Order(StringComparer.Ordinal).ToArray());

        Assert.Equal(SeveralMessages.Keys.Order(StringComparer.Ordinal), several.Keys.Order(StringComparer.Ordinal));
        Assert.All(SeveralMessages, entry =>
        {
            Assert.Equal(entry.Value.Members.Order(StringComparer.Ordinal), several[entry.Key]);
            Assert.False(string.IsNullOrWhiteSpace(entry.Value.Reason));
        });
    }

    [Fact]
    public void Every_code_lives_at_the_path_it_names()
    {
        var listed = SeveralMessages.Values.SelectMany(entry => entry.Members).ToHashSet(StringComparer.Ordinal);

        var misplaced = Members()
            .Where(member => member.Path != member.Error.Code && !listed.Contains(member.Path))
            .Select(member => $"{member.Path} ({member.Error.Code})");

        Assert.Empty(misplaced);
    }

    [Fact]
    public void Every_code_is_defined_once_unless_it_has_several_messages()
    {
        var repeated = Members()
            .GroupBy(member => member.Error.Code)
            .Where(code => code.Count() > 1 && !SeveralMessages.ContainsKey(code.Key))
            .Select(code => code.Key);

        Assert.Empty(repeated);
    }

    /// <summary>
    /// An error is defined only in <c>Common/Errors/</c>: a <c>Error.Kind(...)</c> call anywhere else in the licensing
    /// sources would bypass one code, one kind and one message.
    /// </summary>
    [Fact]
    public void No_error_is_defined_outside_the_catalogue()
    {
        var sources = Path.Combine(RepositoryRoot(), "src/backend/licensing");
        var catalogue = Path.Combine(sources, "Intelibill.Licensing.Application", "Common", "Errors") + Path.DirectorySeparatorChar;

        var literals = Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.StartsWith(catalogue, StringComparison.Ordinal) && !IsBuildOutput(file))
            .SelectMany(file => File.ReadLines(file).Select((line, index) => (file, line, number: index + 1)))
            .Where(entry => ErrorDefinition().IsMatch(entry.line))
            .Select(entry => $"{Path.GetRelativePath(sources, entry.file)}:{entry.number}");

        Assert.Empty(literals);
    }

    [Fact]
    public void The_catalogue_is_read_in_full()
    {
        var members = Members().ToArray();

        Assert.Contains(members, member => member.Path == "Admin.SessionEnded");
        Assert.Contains(members, member => member.Path == "Catalogue.Incomplete");
        Assert.Contains(members, member => member.Path == "Mfa.Throttled" && member.Error.NumericType == 429);
        Assert.Contains(members, member => member.Path == "Mfa.Unavailable");
        Assert.Equal(members.Length, members.Select(member => member.Path).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// Every catalogue member, internal ones included, in every group at any depth: properties, fields, and methods called
    /// with default arguments (their metadata varies, never their code, kind or message). A group nested inside another
    /// gets a dotted path, which no code names, so the path fact reports it.
    /// </summary>
    private static IEnumerable<(string Path, Error Error)> Members() =>
        typeof(Errors).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(group => Members(group, group.Name));

    private static IEnumerable<(string Path, Error Error)> Members(Type group, string path)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var property in group.GetProperties(flags).Where(property => property.PropertyType == typeof(Error)))
            yield return ($"{path}.{property.Name}", (Error)property.GetValue(null)!);
        foreach (var field in group.GetFields(flags).Where(field => field.FieldType == typeof(Error)))
            yield return ($"{path}.{field.Name}", (Error)field.GetValue(null)!);
        foreach (var method in group.GetMethods(flags).Where(method => method.ReturnType == typeof(Error) && !method.IsSpecialName))
            yield return ($"{path}.{method.Name}", (Error)method.Invoke(null, Defaults(method))!);
        foreach (var nested in group.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        {
            foreach (var member in Members(nested, $"{path}.{nested.Name}"))
                yield return member;
        }
    }

    private static bool IsBuildOutput(string file) =>
        file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return directory.FullName;
    }

    [GeneratedRegex(@"\bError\.(Validation|Conflict|NotFound|Unauthorized|Forbidden|Failure|Unexpected|Custom)\s*\(")]
    private static partial Regex ErrorDefinition();

    private static object?[] Defaults(MethodInfo method) =>
        [.. method.GetParameters().Select(parameter => parameter.ParameterType.IsValueType
            ? Activator.CreateInstance(parameter.ParameterType)
            : null)];
}
