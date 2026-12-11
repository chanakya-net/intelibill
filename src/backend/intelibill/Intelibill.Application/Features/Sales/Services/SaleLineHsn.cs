using ErrorOr;
using Intelibill.Application.Common.Errors;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Resolves master HSN/SAC codes for sale lines and checks client/device consistency.</summary>
public static class SaleLineHsn
{
    public const string OfflineMismatchWarning = "HSN on device differs from item master";

#pragma warning disable CA1062 // An explicit null guard on line would change exception behavior.
    public static string? MasterOf(ValidatedSaleLine line) =>
        HsnCode.Normalize(line.Item?.HsnCode ?? line.Service?.HsnCode);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on lines would change exception behavior.
    public static ErrorOr<Success> CheckClientAgrees(
        IReadOnlyList<ValidatedSaleLine> lines,
        SalesGstMode mode = SalesGstMode.Undeclared)
    {
        if (mode == SalesGstMode.NoGst)
        {
            return Result.Success;
        }

        var mismatched = new List<AffectedSaleLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var clientHsn = HsnCode.Normalize(line.Command.HsnCode);
            if (clientHsn is null)
            {
                continue;
            }

            if (!string.Equals(clientHsn, MasterOf(line), StringComparison.Ordinal))
            {
                mismatched.Add(new AffectedSaleLine(i + 1, line.Command.ItemName, line.Command.Barcode));
            }
        }

        if (mismatched.Count > 0)
        {
            return Errors.Sale.HsnCodeMismatch.WithAffectedLines(mismatched);
        }

        return Result.Success;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on lines and warnings would change exception behavior.
    public static void AddOfflineMismatchWarnings(IReadOnlyList<ValidatedSaleLine> lines, List<string> warnings)
    {
        foreach (var line in lines)
        {
            var deviceHsn = HsnCode.Normalize(line.Command.HsnCode);
            var masterHsn = MasterOf(line);
            if (!string.Equals(deviceHsn, masterHsn, StringComparison.Ordinal))
            {
                warnings.Add(OfflineMismatchWarning);
                return;
            }
        }
    }
#pragma warning restore CA1062
}
