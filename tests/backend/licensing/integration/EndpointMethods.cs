using System.Reflection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;

namespace Intelibill.Licensing.Integration.Tests;

internal static class EndpointMethods
{
    internal static MethodInfo? Get(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.MethodInfo
        ?? endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault();
}
