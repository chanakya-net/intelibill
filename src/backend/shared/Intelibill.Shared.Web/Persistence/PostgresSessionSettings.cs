using Microsoft.EntityFrameworkCore;

namespace Intelibill.Shared.Web.Persistence;

public static class PostgresSessionSettings
{
    public static Task<int> SetLocalConfigAsync(
        this DbContext db,
        string settingName,
        string value,
        CancellationToken cancellationToken) =>
        db.SetLocalConfigsAsync([(settingName, value)], cancellationToken);

    /// <summary>Uses PostgreSQL's timestamp text representation rather than changing the session value's format.</summary>
    public static Task<int> SetLocalConfigAsync(
        this DbContext db,
        string settingName,
        DateTimeOffset value,
        CancellationToken cancellationToken)
    {
        PostgresTransactions.RequireTransaction(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingName);
        // Raw SQL reason: Preserve PostgreSQL's timestamp-to-text conversion when setting transaction-local evaluation clocks.
        return db.Database.ExecuteSqlAsync($"SELECT set_config({settingName}, {value}::text, true)", cancellationToken);
    }

    /// <summary>Sets transaction-local values in one round trip; names and values are both parameters, never SQL identifiers.</summary>
    public static Task<int> SetLocalConfigsAsync(
        this DbContext db,
        ReadOnlySpan<(string Name, string Value)> settings,
        CancellationToken cancellationToken)
    {
        PostgresTransactions.RequireTransaction(db);
        var names = new string[settings.Length];
        var values = new string[settings.Length];
        for (var index = 0; index < settings.Length; index++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(settings[index].Name);
            ArgumentNullException.ThrowIfNull(settings[index].Value);
            names[index] = settings[index].Name;
            values[index] = settings[index].Value;
        }

        if (settings.IsEmpty)
        {
            return Task.FromResult(0);
        }

        // Raw SQL reason: PostgreSQL transaction-local set_config has no LINQ equivalent; unnest parameter arrays in one round trip.
        return db.Database.ExecuteSqlAsync(
            $"SELECT set_config(s.name, s.value, true) FROM unnest({names}, {values}) AS s(name, value)",
            cancellationToken);
    }
}
