namespace HsnFinder.Api.Services.Gst;

public interface IGstRegistrationProvider
{
    Task<GstLookupResult> LookupAsync(string gstin, GstLookupMode mode, CancellationToken cancellationToken);
}

public enum GstLookupMode
{
    Default,
    Refresh
}
