namespace BarcodeAPI.Api.Logging;

/// <summary>Prepares request-supplied text for a log message.</summary>
public static class LogText
{
    /// <summary>
    /// Replaces carriage returns and line feeds with spaces, so a value taken from a request cannot end the
    /// current log line and start a forged one in a plain-text sink.
    /// </summary>
    public static string? SingleLine(string? value) => value?.Replace('\r', ' ').Replace('\n', ' ');
}
