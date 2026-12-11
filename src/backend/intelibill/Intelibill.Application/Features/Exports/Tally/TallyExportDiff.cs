namespace Intelibill.Application.Features.Exports.Tally;

public sealed record TallyVoucherState(
    string RemoteId,
    string Hash,
    string Number,
    string VoucherType,
    DateOnly Date,
    TallyExportAction Action);

public static class TallyExportDiff
{
#pragma warning disable CA1062 // An explicit null guard on current and voided would change exception behavior.
    public static Dictionary<string, TallyExportAction> Build(
        IReadOnlyList<TallyVoucherState> current,
        IReadOnlyList<TallyVoucherState> previous,
        IReadOnlySet<string> voided,
        TallyExportMode mode)
    {
        var known = previous.ToDictionary(item => item.RemoteId, StringComparer.Ordinal);
        var actions = new Dictionary<string, TallyExportAction>(StringComparer.Ordinal);
        foreach (var item in current)
        {
            if (!known.TryGetValue(item.RemoteId, out var prior) || prior.Action == TallyExportAction.Cancel)
            {
                actions.Add(item.RemoteId, TallyExportAction.Create);
            }
            else if (mode == TallyExportMode.Full || !string.Equals(prior.Hash, item.Hash, StringComparison.Ordinal))
            {
                actions.Add(item.RemoteId, TallyExportAction.Alter);
            }
        }

        foreach (var id in voided)
        {
            if (known.TryGetValue(id, out var prior) && prior.Action != TallyExportAction.Cancel)
            {
                actions.TryAdd(id, TallyExportAction.Cancel);
            }
        }

        return actions;
    }
#pragma warning restore CA1062
}
