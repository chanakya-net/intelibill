using System.IO.Compression;
using System.Xml.Linq;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyExportPackage
{
    internal const string MastersEntryName = "1-masters.xml";
    internal const string VouchersEntryName = "2-vouchers.xml";

    private static readonly DateTimeOffset MinZipTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MaxZipTimestamp = new(2107, 12, 31, 23, 59, 58, TimeSpan.Zero);

    internal static byte[] Build(
        XDocument mastersDocument,
        XDocument vouchersDocument,
        DateTimeOffset timestamp)
    {
        using var stream = new MemoryStream();
        WriteToStream(
            stream,
            entryStream => TallyEnvelopeWriter.WriteToStream(entryStream, mastersDocument),
            entryStream => TallyEnvelopeWriter.WriteToStream(entryStream, vouchersDocument),
            timestamp);
        return stream.ToArray();
    }

    internal static void WriteToStream(
        Stream destination,
        Action<Stream> writeMasters,
        Action<Stream> writeVouchers,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(writeMasters);
        ArgumentNullException.ThrowIfNull(writeVouchers);

        var normalizedTimestamp = NormalizeZipTimestamp(timestamp);
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);

        cancellationToken.ThrowIfCancellationRequested();
        WriteEntry(archive, MastersEntryName, writeMasters, normalizedTimestamp);

        cancellationToken.ThrowIfCancellationRequested();
        WriteEntry(archive, VouchersEntryName, writeVouchers, normalizedTimestamp);
    }

    internal static async Task WriteToStreamAsync(
        Stream destination,
        Func<Stream, CancellationToken, Task> writeMasters,
        Func<Stream, CancellationToken, Task> writeVouchers,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(writeMasters);
        ArgumentNullException.ThrowIfNull(writeVouchers);

        var normalizedTimestamp = NormalizeZipTimestamp(timestamp);
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);

        cancellationToken.ThrowIfCancellationRequested();
        await WriteEntryAsync(archive, MastersEntryName, writeMasters, normalizedTimestamp, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        await WriteEntryAsync(archive, VouchersEntryName, writeVouchers, normalizedTimestamp, cancellationToken);
    }

    private static void WriteEntry(
        ZipArchive archive,
        string entryName,
        Action<Stream> writeContent,
        DateTimeOffset timestamp)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        entry.LastWriteTime = timestamp;
        using var entryStream = entry.Open();
        writeContent(entryStream);
    }

    private static async Task WriteEntryAsync(
        ZipArchive archive,
        string entryName,
        Func<Stream, CancellationToken, Task> writeContent,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        entry.LastWriteTime = timestamp;
        await using var entryStream = entry.Open();
        await writeContent(entryStream, cancellationToken);
    }

    private static DateTimeOffset NormalizeZipTimestamp(DateTimeOffset timestamp)
    {
        var utc = timestamp.ToUniversalTime();
        if (utc < MinZipTimestamp)
        {
            return MinZipTimestamp;
        }

        if (utc > MaxZipTimestamp)
        {
            return MaxZipTimestamp;
        }

        // DOS zip headers store 2-second granularity; normalising keeps bytes identical across hosts.
        var evenSeconds = utc.Second - (utc.Second % 2);
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, evenSeconds, TimeSpan.Zero);
    }
}
