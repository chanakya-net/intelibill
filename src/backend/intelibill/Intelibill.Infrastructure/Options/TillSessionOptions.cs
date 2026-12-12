namespace Intelibill.Infrastructure.Options;

public sealed class TillSessionOptions
{
    public const string SectionName = "TillSessions";
    public bool MixedTenderEnabled { get; set; }
}
