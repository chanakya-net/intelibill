namespace Intelibill.Application.Common.Gst;

/// <summary>Catalogue readiness gaps that would block GST invoice issue for a Regular shop.</summary>
public enum GstCatalogueGap
{
    MissingHsn = 1,
    ShortHsn = 2,
    ClassRequired = 3,
}

public sealed record GstGapCounts(int MissingHsn, int ShortHsn, int ClassRequired)
{
    public static readonly GstGapCounts Zero = new(0, 0, 0);
}
