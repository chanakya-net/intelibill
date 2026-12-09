namespace HsnFinder.Api.Configuration;

public sealed class GstLookupSettings
{
    public GstLookupProvider Provider { get; set; } = GstLookupProvider.IndiaCos;
    public GstProviderCredentials IndiaCos { get; set; } = new();
    public GstProviderCredentials GstinApi { get; set; } = new();
}

public enum GstLookupProvider
{
    IndiaCos,
    GstinApi
}

public sealed class GstProviderCredentials
{
    public string ApiKey { get; set; } = "";

    public bool HasUsableKey => ApiKey is { Length: > 0 } && ApiKey.All(character => character is >= '!' and <= '~');
}
