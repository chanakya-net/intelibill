using System.Net.Http.Json;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A cookie jar the test controls: it can be copied to replay exactly what a browser held,
/// including onto another replica, without the framework handler merging or dropping cookies.
/// </summary>
internal sealed class SessionRefreshCookieBrowser(
    HttpClient client,
    OwnerBootstrapTests.TestClock? clock = null,
    string? totpSeed = null) : IDisposable
{
    internal const string Origin = "https://localhost";
    private readonly Dictionary<string, string> _jar = [with(StringComparer.Ordinal)];
    private readonly OwnerBootstrapTests.TestClock? _clock = clock;
    private readonly string? _totpSeed = totpSeed;

    internal string? this[string name] => _jar.GetValueOrDefault(name);

    internal SessionRefreshCookieBrowser Fork(HttpClient other)
    {
        var copy = new SessionRefreshCookieBrowser(other, _clock, _totpSeed);
        foreach (var (name, value) in _jar)
        {
            copy._jar[name] = value;
        }

        return copy;
    }

    internal void Forget(string name) => _jar.Remove(name);

    internal void Set(string name, string value) => _jar[name] = value;

    internal string NextTotp()
    {
        if (_clock is null || _totpSeed is null)
        {
            throw new InvalidOperationException("This test browser was not signed in with a TOTP seed and test clock.");
        }

        _clock.Advance(TimeSpan.FromSeconds(30));
        return MfaEnrollmentTests.SignInOtp(_totpSeed, _clock.GetUtcNow());
    }

    internal async Task RefreshAsync()
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/auth/refresh",
            csrf: await CatalogueAdminFixture.ProofAsync(this));
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    internal IReadOnlyDictionary<string, string> SnapshotCookies() =>
        new Dictionary<string, string>(_jar, StringComparer.Ordinal);

    internal static SessionRefreshCookieBrowser FromSnapshot(
        HttpClient client,
        IReadOnlyDictionary<string, string> cookies,
        OwnerBootstrapTests.TestClock? clock = null,
        string? totpSeed = null)
    {
        var browser = new SessionRefreshCookieBrowser(client, clock, totpSeed);
        foreach (var (name, value) in cookies)
        {
            browser._jar[name] = value;
        }

        return browser;
    }

    internal async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null,
        string? csrf = null, string origin = Origin, string csrfHeader = "X-Admin-CSRF")
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        }

        if (method != HttpMethod.Get)
        {
            request.Headers.Add("Origin", origin);
        }

        if (csrf is not null)
        {
            request.Headers.Add(csrfHeader, csrf);
        }

        if (_jar.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _jar.Select(pair => pair.Key + "=" + pair.Value)));
        }

        var response = await client.SendAsync(request);
        Absorb(response);
        return response;
    }

    private void Absorb(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var headers))
        {
            return;
        }

        foreach (var header in headers)
        {
            var pair = header.Split(';', 2)[0].Split('=', 2);
            var expired = pair[1].Length == 0
                || header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)
                || header.Contains("max-age=0", StringComparison.OrdinalIgnoreCase);
            if (expired)
            {
                _jar.Remove(pair[0]);
            }
            else
            {
                _jar[pair[0]] = pair[1];
            }
        }
    }

    public void Dispose() => client.Dispose();
}
