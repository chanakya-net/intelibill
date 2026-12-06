using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Production <see cref="IGstReturnFiguresSource"/> for <see cref="GstReturnType.Gstr1"/> and
/// <see cref="GstReturnType.Iff"/>. Refuses to compute figures for prepare/file when any blocking
/// GSTR-1 checklist item (other than <c>PeriodNotEnded</c>, which the period entity rejects directly) is present.
/// </summary>
public sealed class Gstr1FiguresSource(
    GstReturnType returnType,
    Gstr1ReportLoader loader) : IGstReturnFiguresSource
{
    public GstReturnType Type => returnType;

    public async Task<ErrorOr<GstReturnFigures>> ComputeAsync(
        GstReturnPeriodKey key,
        CancellationToken cancellationToken = default)
    {
        var loaded = await loader.LoadInCurrentTransactionAsync(key, cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var blocking = loaded.Value.Report.Checklist
            .Where(item => item.Severity == Gstr1ChecklistSeverity.Blocking
                && !string.Equals(item.Code, Gstr1ChecklistCodes.PeriodNotEnded, StringComparison.Ordinal))
            .ToArray();

        if (blocking.Length > 0)
        {
            var codes = blocking.Select(item => item.Code).ToArray();
            var counts = blocking.ToDictionary(item => item.Code, item => item.Count, StringComparer.Ordinal);
            return AppErrors.GstReturn.Gstr1BlockingIssues(codes, counts);
        }

        return new GstReturnFigures(loaded.Value.CanonicalJson, loaded.Value.FiguresHash);
    }
}
