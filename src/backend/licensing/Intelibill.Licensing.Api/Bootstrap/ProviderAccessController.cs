using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Bootstrap;

/// <summary>
/// The console's probe of provider business access: the business policy alone decides, and an allowed caller gets an
/// empty 204. It reads and changes nothing, so it dispatches no message.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = BootstrapAuthorization.BusinessPolicy)]
public sealed class ProviderAccessController : ControllerBase
{
    [HttpGet("access")]
    public IResult ProbeAccess() => Results.NoContent();
}
