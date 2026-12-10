using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Licensing.Api.Mvc;

internal static class LicensingControllers
{
    /// <summary>
    /// MVC for licensing controllers, answering bad input as the Minimal API endpoints did (conversion rule 5): no
    /// <c>[ApiController]</c>, values bound by <see cref="MinimalApiValueBinder"/>, binding failures answered by
    /// <see cref="MinimalApiBindingParityFilter"/> and no MVC model validation. Responses are <c>IResult</c>s, so
    /// JSON keeps the Minimal API serializer options; neither JSON options type is configured here.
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
        });
        services.Replace(ServiceDescriptor.Singleton<IObjectModelValidator, SkipModelValidation>());
        return builder;
    }
}
