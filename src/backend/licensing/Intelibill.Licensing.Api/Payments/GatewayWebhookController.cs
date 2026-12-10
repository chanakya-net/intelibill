using System.Security.Cryptography;
using Intelibill.Licensing.Application.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Wolverine;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// A payment provider's webhook. Anonymous to the authorization pipeline: the bounded raw body is read and the
/// provider's signature verified over those exact bytes before anything is stored, so a forged call is a bare 401.
/// </summary>
[AllowAnonymous]
[Route("api/payments/webhooks/{provider}")]
public sealed partial class GatewayWebhookController(IMessageBus bus, ILoggerFactory loggers) : ControllerBase
{
    private const int Limit = 64 * 1024;

    /// <summary>The category these logs were written under before the receipt was dispatched; log filters name it.</summary>
    private const string LogCategory = "Intelibill.Licensing.Application.Payments.ReceiveGatewayWebhookHandler";

    private readonly ILogger logger = loggers.CreateLogger(LogCategory);

    [HttpPost]
    public async Task<IResult> ReceiveAsync([FromRoute] string provider)
    {
        Response.Headers.CacheControl = "no-store";
        if (Request.ContentLength > Limit)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        var ct = HttpContext.RequestAborted;
        try
        {
            var body = new byte[Limit + 1];
            var length = await Request.Body.ReadAtLeastAsync(body, body.Length, false, ct);
            if (length > Limit)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var headers = Request.Headers.Where(pair => pair.Value.Count == 1)
                .ToDictionary(pair => pair.Key, pair => pair.Value[0]!, StringComparer.OrdinalIgnoreCase);
            var receipt = await bus.InvokeAsync<GatewayWebhookReceipt>(
                new ReceiveGatewayWebhookCommand(provider, body.AsMemory(0, length), headers), ct);
            return receipt switch
            {
                GatewayWebhookReceipt.Disabled => Results.NotFound(),
                GatewayWebhookReceipt.Rejected => Rejected(),
                _ => Results.NoContent()
            };
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or CryptographicException)
        {
            ct.ThrowIfCancellationRequested();
            StorageUnavailable(logger);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private IResult Rejected()
    {
        AuthenticationRejected(logger);
        return Results.Unauthorized();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Payment webhook authentication rejected.")]
    private static partial void AuthenticationRejected(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment webhook receipt unavailable.")]
    private static partial void StorageUnavailable(ILogger logger);
}
