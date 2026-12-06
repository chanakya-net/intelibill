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
        var normalizedTimestamp = NormalizeZipTimestamp(timestamp);
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, MastersEntryName, TallyEnvelopeWriter.ToUtf8Bytes(mastersDocument), normalizedTimestamp);
            WriteEntry(archive, VouchersEntryName, TallyEnvelopeWriter.ToUtf8Bytes(vouchersDocument), normalizedTimestamp);
        }

        return stream.ToArray();
    }

    private static void WriteEntry(
        ZipArchive archive,
        string entryName,
        byte[] content,
        DateTimeOffset timestamp)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        entry.LastWriteTime = timestamp;
        using var entryStream = entry.Open();
        entryStream.Write(content, 0, content.Length);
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
