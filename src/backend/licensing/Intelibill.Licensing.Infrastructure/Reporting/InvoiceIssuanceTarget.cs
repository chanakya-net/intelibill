using System.Globalization;
using Intelibill.Licensing.Application.Reporting;
using Microsoft.Extensions.Configuration;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// Parses <c>Reporting:InvoiceIssuanceTarget</c> as an explicit, representable, nonnegative invariant elapsed duration
/// at PostgreSQL microsecond precision. Missing or invalid inputs stay explicit and never default to an invented SLA.
/// </summary>
internal sealed class InvoiceIssuanceTarget(IConfiguration configuration) : IInvoiceIssuanceTargetPolicy
{
    public const string ConfigKey = "Reporting:InvoiceIssuanceTarget";

    private static readonly TimeSpan MaxTarget = TimeSpan.FromDays(36_500);

    public InvoiceIssuanceTargetSnapshot Read() => Parse(configuration[ConfigKey]);

    internal static InvoiceIssuanceTargetSnapshot Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return new(InvoiceIssuancePolicyV1.NotConfigured, null, null);
        }

        if (!string.Equals(raw, raw.Trim(), StringComparison.Ordinal)
            || !TimeSpan.TryParseExact(raw, "c", CultureInfo.InvariantCulture, out var parsed)
            || parsed < TimeSpan.Zero
            || parsed > MaxTarget
            || parsed.Ticks % 10 != 0)
        {
            return new(InvoiceIssuancePolicyV1.Invalid, null, null);
        }

        return new(
            InvoiceIssuancePolicyV1.Configured,
            parsed,
            parsed.ToString("c", CultureInfo.InvariantCulture));
    }
}
