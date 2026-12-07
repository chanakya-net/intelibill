using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

internal static class Gstr3bWriteRegistration
{
    public static void AddGstr3bWrites(this IServiceCollection services)
    {
        services.AddScoped<Gstr3bAccess>();
        services.AddScoped<Gstr3bWriteScope>();
    }
}
