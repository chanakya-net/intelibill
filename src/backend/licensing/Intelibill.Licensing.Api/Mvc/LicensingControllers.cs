using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Api.Mvc;

internal static class LicensingControllers
{
    private const int MinimalApiBodyDepth = 64;

    /// <summary>
    /// MVC for licensing controllers, answering bad input as the Minimal API endpoints did (the licensing binding-parity contract): no
    /// <c>[ApiController]</c>, values bound by <see cref="MinimalApiValueBinder"/>, binding failures answered by
    /// <see cref="MinimalApiBindingParityFilter"/> and no MVC model validation. Responses are <c>IResult</c>s, so
    /// JSON responses keep the Minimal API serializer options. MVC's own JSON options read <c>[FromBody]</c> only, and
    /// read it as deep as a Minimal API body. Actions marked <see cref="LocalOnlyAttribute"/> exist only in Development
    /// and Testing.
    /// </summary>
    internal static IMvcBuilder AddLicensingControllers(this IServiceCollection services)
    {
        var builder = services.AddControllers(options =>
        {
            options.ModelBinderProviders.Insert(0, new MinimalApiValueBinderProvider());
            options.Filters.Add<MinimalApiBindingParityFilter>(MinimalApiBindingParityFilter.Order);
            // A Minimal API endpoint reads a form only for a [FromForm] parameter. MVC's form value providers read
            // any form body as soon as a parameter binds, which would consume a body a controller reads itself.
            options.ValueProviderFactories.RemoveType<FormValueProviderFactory>();
            options.ValueProviderFactories.RemoveType<JQueryFormValueProviderFactory>();
            options.ValueProviderFactories.RemoveType<FormFileValueProviderFactory>();
            // MVC records a body's JSON error under the error's path and throws (500) when the path is deeper than
            // this. A body read to MinimalApiBodyDepth fails with a path of at most that many levels below "$".
            // Licensing binds no complex type from values, the other thing this limits.
            options.MaxModelBindingRecursionDepth = MinimalApiBodyDepth + 1;
        });
        // A Minimal API body reads with the HTTP JSON options, whose unset depth means 64; MVC sets its own to 32.
        builder.AddJsonOptions(options => options.JsonSerializerOptions.MaxDepth = MinimalApiBodyDepth);
        services.Replace(ServiceDescriptor.Singleton<IObjectModelValidator, SkipModelValidation>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<MvcOptions>, LocalOnlyActions>());
        return builder;
    }
}
