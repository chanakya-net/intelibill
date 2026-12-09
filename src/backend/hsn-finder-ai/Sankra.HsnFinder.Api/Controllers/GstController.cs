using System.Text.RegularExpressions;
using HsnFinder.Api.Models.Responses;
using HsnFinder.Api.Services.Gst;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HsnFinder.Api.Controllers;

[ApiController]
[Route("api/v1/gst")]
[EnableRateLimiting("gst-lookup-policy")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class GstController(GstLookupService lookups) : ControllerBase
{
    [HttpGet("{gstin}")]
    [EndpointSummary("Look up a GST registration by GSTIN")]
    [ProducesResponseType<ApiResponse<GstRegistration>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<GstRegistration>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiResponse<GstRegistration>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiResponse<GstRegistration>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<string>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ApiResponse<GstRegistration>>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<ApiResponse<GstRegistration>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Lookup(
        [FromRoute] string? gstin,
        CancellationToken cancellationToken,
        [FromQuery] bool refresh = false)
    {
        gstin = gstin?.Trim();
        if (gstin is null || !GstinPattern().IsMatch(gstin))
        {
            return BadRequest(ApiResponse<GstRegistration>.Fail(GstLookupErrors.InvalidGstin));
        }

        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<GstRegistration>.Fail(GstLookupErrors.InvalidRefresh));
        }

        var mode = refresh ? GstLookupMode.Refresh : GstLookupMode.Default;
        var result = await lookups.LookupAsync(gstin.ToUpperInvariant(), mode, cancellationToken);
        if (result.RetryAfter is not null)
        {
            Response.Headers.RetryAfter = result.RetryAfter.ToString();
        }

        var body = new ApiResponse<GstRegistration>(result.Registration is not null, result.Registration, result.Error);
        return StatusCode((int)result.Status, body);
    }

    [GeneratedRegex(@"\A[0-9]{2}[A-Za-z]{5}[0-9]{4}[A-Za-z][1-9A-Za-z][Zz][0-9A-Za-z]\z")]
    private static partial Regex GstinPattern();
}
