using System.Text.Json.Nodes;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>Owns one observer subscription and captures successful signed exchanges without consuming their content.</summary>
internal sealed class SignedResponseRecorder : IDisposable
{
    private readonly EntitlementDeliveryTransport _transport;
    private readonly IReadOnlySet<string> _paths;
    private readonly Func<HttpResponseMessage, byte[], Task<JsonObject>> _answer;
    private readonly Action<JsonObject, byte[]>? _describeRequest;
    private readonly Lock _gate = new();
    private readonly List<SignedCall> _calls = [];

    internal SignedResponseRecorder(

        EntitlementDeliveryTransport transport,
        IReadOnlySet<string> paths,
        Func<HttpResponseMessage, byte[], Task<JsonObject>> answer,
        Action<JsonObject, byte[]>? describeRequest = null)
    {
        _transport = transport;
        _paths = paths;
        _answer = answer;
        _describeRequest = describeRequest;
        transport.ResponseObserved += RecordAsync;
    }

    internal SignedCall Find(
        string path,
        Func<byte[], bool>? which)
    {
        SignedCall? call;
        lock (_gate)
        {
            call = _calls.FirstOrDefault(item => item.Path == path && (which is null || which(item.Request.Body ?? [])));
        }

        Assert.True(call is not null, $"{path}: no successful signed call was observed.");
        return call;
    }

    public void Dispose() => _transport.ResponseObserved -= RecordAsync;

    private async Task RecordAsync(
        HttpRequestMessage request,
        HttpResponseMessage response,
        CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (!_paths.Contains(path) || !response.IsSuccessStatusCode)
        {
            return;
        }

        await response.Content.LoadIntoBufferAsync(ct);
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        var recorded = new RecordedDelegatedRequest(

            request.Method,
            request.RequestUri,
            [.. request.Headers.Select(header => (header.Key, header.Value.ToArray()))],
            body,
            request.Content?.Headers.ContentType?.ToString());
        var answer = await _answer(response, body ?? []);
        var description = new JsonObject
        {
            ["method"] = request.Method.Method,
            ["path"] = path,
            ["contentType"] = request.Content?.Headers.ContentType?.ToString(),
        };
        _describeRequest?.Invoke(description, body ?? []);
        answer["request"] = description;
        lock (_gate)
        {
            _calls.Add(new SignedCall(path, answer, recorded));
        }
    }

    internal sealed record SignedCall(string Path, JsonObject Answer, RecordedDelegatedRequest Request);
}
