using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Unit.Tests;

/// <summary>
/// Every provider audit action licensing writes can be read back: it has one entry with its own wire name and an
/// outcome the audit history understands. Audit reads themselves are written but listed only when asked for.
/// </summary>
public sealed class AdminAuditActionsTests
{
    private static readonly string[] Outcomes = ["denied", "failed", "succeeded"];

    [Fact]
    public void Every_audit_action_has_one_entry_with_its_own_name_and_a_known_outcome()
    {
        var entries = Enum.GetValues<BootstrapAuditAction>().Select(AdminAuditActions.Get).ToArray();

        Assert.Equal(entries.Length, entries.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(entries, entry => Assert.Contains(entry.Outcome, Outcomes));
    }

    [Fact]
    public void The_full_history_lists_every_action_except_audit_reads()
    {
        var expected = Enum.GetValues<BootstrapAuditAction>().Where(action => action != BootstrapAuditAction.AuditReadSucceeded);

        Assert.Equal(expected, AdminAuditActions.Readable(null));
        Assert.Equal([BootstrapAuditAction.AuditReadSucceeded], AdminAuditActions.Readable(BootstrapAuditAction.AuditReadSucceeded));
    }
}
