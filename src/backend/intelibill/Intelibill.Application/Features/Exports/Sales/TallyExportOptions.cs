namespace Intelibill.Application.Features.Exports.Sales;

public sealed record TallyExportOptions(string? CompanyName = null)
{
    public static TallyExportOptions Default { get; } = new();
}
