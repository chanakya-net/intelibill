using ErrorOr;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Resolves master HSN/SAC codes for sale lines and checks client/device consistency.</summary>
public static class SaleLineHsn
{
    public const string OfflineMismatchWarning = "HSN on device differs from item master";

    public static string? MasterOf(ValidatedSaleLine line) =>
        HsnCode.Normalize(line.Item?.HsnCode ?? line.Service?.HsnCode);

    public static ErrorOr<Success> CheckClientAgrees(IReadOnlyList<ValidatedSaleLine> lines)
    {
        foreach (var line in lines)
        {
            var clientHsn = HsnCode.Normalize(line.Command.HsnCode);
            if (clientHsn is null)
                continue;

            if (!string.Equals(clientHsn, MasterOf(line), StringComparison.Ordinal))
                return Errors.Sale.HsnCodeMismatch;
        }

        return Result.Success;
    }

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
}
