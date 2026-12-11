using System.Globalization;
using Intelibill.Application.Common.Audit;
using JasperFx.CommandLine;

namespace Intelibill.Api.Commands;

public sealed class RebuildAuditTableCliInput : NetCoreInput
{
    [Description("First UTC day to rebuild (yyyy-MM-dd)")]
    public string FromDayFlag { get; set; } = string.Empty;

    [Description("Last UTC day to rebuild (yyyy-MM-dd); defaults to --from-day")]
    public string? ToDayFlag { get; set; }

    [Description("Optional shop UUID to rebuild; omit to rebuild all shops present in Blob for the day range")]
    public string? ShopFlag { get; set; }
}

[Description("Rebuild daily audit Azure Tables from the immutable Blob archive", Name = "audit-rebuild-table")]
public sealed class RebuildAuditTableCliCommand : JasperFxAsyncCommand<RebuildAuditTableCliInput>
{
#pragma warning disable CA1062 // An explicit null guard on input would change exception behavior.
    public override async Task<bool> Execute(RebuildAuditTableCliInput input)
    {
        if (!TryParseDay(input.FromDayFlag, out var fromDay))
        {
            Console.Error.WriteLine("Invalid --from-day value; expected yyyy-MM-dd.");
            return false;
        }

        var toDay = fromDay;
        if (!string.IsNullOrWhiteSpace(input.ToDayFlag) && !TryParseDay(input.ToDayFlag, out toDay))
        {
            Console.Error.WriteLine("Invalid --to-day value; expected yyyy-MM-dd.");
            return false;
        }

        if (fromDay > toDay)
        {
            Console.Error.WriteLine("--from-day must be on or before --to-day.");
            return false;
        }

        Guid? shopId = null;
        if (!string.IsNullOrWhiteSpace(input.ShopFlag))
        {
            if (!Guid.TryParse(input.ShopFlag, out var parsedShop) || parsedShop == Guid.Empty)
            {
                Console.Error.WriteLine("Invalid --shop value; expected a non-empty UUID.");
                return false;
            }

            shopId = parsedShop;
        }

        using var host = input.BuildHost();
        using var scope = host.Services.CreateScope();
        var readConfig = scope.ServiceProvider.GetRequiredService<IAuditReadConfiguration>();
        if (!readConfig.IsArchiveEnabled)
        {
            Console.Error.WriteLine("Audit archive storage is disabled in this environment.");
            return false;
        }

        var rebuilder = scope.ServiceProvider.GetRequiredService<IAuditTableRebuilder>();
        var result = await rebuilder.RebuildAsync(shopId, fromDay, toDay, CancellationToken.None);

        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Rebuilt audit tables for {fromDay:yyyy-MM-dd}..{toDay:yyyy-MM-dd}: " +
                $"shops={result.ShopsProcessed}, days={result.DaysProcessed}, " +
                $"eventsIndexed={result.EventsIndexed}, duplicatesSkipped={result.DuplicateEventsSkipped}."));
        return true;
    }
#pragma warning restore CA1062

    private static bool TryParseDay(string? value, out DateOnly day) =>
        DateOnly.TryParseExact(
            value?.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out day);
}
