using JasperFx;
using JasperFx.CodeGeneration;

namespace Intelibill.Shared.Web.Messaging;

public static class WolverineCodeGenerationExtensions
{
    internal static IServiceCollection AddProductionWolverineCodeGeneration(
        this IServiceCollection services)
    {
        services.CritterStackDefaults(ConfigureForProduction);
        return services;
    }

    public static void ConfigureForProduction(JasperFxOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Production.GeneratedCodeMode = TypeLoadMode.Static;
        options.Production.AssertAllPreGeneratedTypesExist = true;
    }
}
