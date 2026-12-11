namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// A provider's webhook delivery: the exact bounded body its signature covers and the request's single-valued headers.
/// </summary>
public sealed record ReceiveGatewayWebhookCommand(string Provider, ReadOnlyMemory<byte> Body,
    IReadOnlyDictionary<string, string> Headers)
{
    /// <summary>The body and the signature headers are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReceiveGatewayWebhookCommand);
}
