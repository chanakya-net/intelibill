using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Intelibill.Licensing.Integration.Tests;

internal sealed class EntitlementDeliveryTraffic(bool countAll = false) : IStartupFilter
{
    private int _count;
    internal int Count => Volatile.Read(ref _count);

    internal void Observe(Microsoft.AspNetCore.Http.PathString path)
    {
        if (countAll || path == EntitlementSnapshotsV1.SnapshotPath ||
            path == EntitlementSnapshotsV1.AcknowledgementPath ||
            path == EntitlementSnapshotsV1.ReconciliationPath)
        {
            Interlocked.Increment(ref _count);
        }
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, pipeline) =>
        {
            Observe(context.Request.Path);
            return pipeline(context);
        });
        next(app);
    };
}

internal sealed class EntitlementDeliveryTransport : IDisposable
{
    private const string SourceKey = "fixture-snapshot";
    private const string MerchantKey = "fixture-merchant";
    private readonly RSA _source = TestRsaKeys.Create(TestRsaKeyPurpose.EntitlementSource);
    private readonly RSA _merchant = TestRsaKeys.Create(TestRsaKeyPurpose.EntitlementMerchant);
    private HttpMessageInvoker? _toMerchant;
    private HttpMessageInvoker? _toLicensing;
    private Uri? _merchantOrigin;
    private Uri? _licensingOrigin;

    internal BillingDelegationClock LeaseClock { get; } = new() { Now = BillingAccountsFixture.WholeSecondNow().AddMinutes(1) };
    internal Action<HttpRequestMessage>? BeforeSend { get; set; }
    internal Func<HttpRequestMessage, CancellationToken, Task>? BeforeDispatch { get; set; }
    internal Func<HttpRequestMessage, HttpResponseMessage, CancellationToken, Task>? AfterCommit { get; set; }

    internal event Func<HttpRequestMessage, HttpResponseMessage, CancellationToken, Task>? ResponseObserved;

    internal async Task ObserveResponseAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
    {
        if (AfterCommit is { } fault)
        {
            await fault(request, response, ct);
        }

        if (ResponseObserved is not { } observers)
        {
            return;
        }

        foreach (Func<HttpRequestMessage, HttpResponseMessage, CancellationToken, Task> observer in observers.GetInvocationList())
        {
            await observer(request, response, ct);
        }
    }

    internal void AddSettings(Dictionary<string, string?> settings, bool licensing)
    {
        var local = licensing ? _source : _merchant;
        var peer = licensing ? _merchant : _source;
        var section = EntitlementSnapshotsV1.Section;
        settings[$"{section}:Enabled"] = "true";
        settings[$"{section}:PeerOrigin"] = licensing ? "https://merchant.test" : "https://licensing.test";
        settings[$"{section}:LocalKeyId"] = licensing ? SourceKey : MerchantKey;
        settings[$"{section}:LocalPrivateKeyPem"] = local.ExportPkcs8PrivateKeyPem();
        settings[$"{section}:PublicKeys:{(licensing ? MerchantKey : SourceKey)}"] = peer.ExportSubjectPublicKeyInfoPem();
    }

    internal void Connect(AccessStatusFixture.Hosts hosts, Uri merchant, Uri licensing, bool browser)
    {
        _merchantOrigin = merchant;
        _licensingOrigin = licensing;
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        _toMerchant = new HttpMessageInvoker(browser ? LocalSockets() : hosts.Merchant.Server.CreateHandler());
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        _toLicensing = new HttpMessageInvoker(browser ? LocalSockets() : hosts.Licensing.Server.CreateHandler());
#pragma warning restore CA2000
    }

    internal HttpMessageHandler Bridge(bool licensing) => new BridgeHandler(this, licensing);

    private static SocketsHttpHandler LocalSockets() => new() { AllowAutoRedirect = false, UseProxy = false, UseCookies = false };

    private sealed class BridgeHandler(EntitlementDeliveryTransport fixture, bool licensing) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var next = licensing ? fixture._toMerchant : fixture._toLicensing;
            var origin = licensing ? fixture._merchantOrigin : fixture._licensingOrigin;
            if (next is null || origin is null)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            request.RequestUri = new Uri(origin, request.RequestUri!.PathAndQuery);
            fixture.BeforeSend?.Invoke(request);
            if (fixture.BeforeDispatch is { } dispatch)
            {
                await dispatch(request, cancellationToken);
            }

            var response = await next.SendAsync(request, cancellationToken);
            try
            {
                await fixture.ObserveResponseAsync(request, response, cancellationToken);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    internal Task<HttpRequestMessage> SignedAsync(EntitlementSnapshotV1 snapshot, TimeProvider clock) =>
        SignedAsync(JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json), clock);

    internal async Task<HttpRequestMessage> SignedAsync(byte[] body, TimeProvider clock, bool merchant = false,
        string path = EntitlementSnapshotsV1.SnapshotPath, ServiceAssertionPurpose? purpose = null)
    {
        var rsa = merchant ? _merchant : _source;
        var token = await SignedServiceAssertion.SignAsync(purpose ?? (merchant ? SignedServiceAssertion.MerchantEvents :
            SignedServiceAssertion.LicensingDelivery), merchant ? MerchantKey : SourceKey, path, body, clock,
            (input, _) => ValueTask.FromResult(rsa.SignData(input, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)),
            CancellationToken.None);
        return Request(body, path, token);
    }

    internal static HttpRequestMessage Request(byte[] body, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    public void Dispose()
    {
        _toMerchant?.Dispose();
        _toLicensing?.Dispose();
        _source.Dispose();
        _merchant.Dispose();
    }
}
