using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Api.Mvc;

/// <summary>
/// Removes every <see cref="LocalOnlyAttribute"/> action outside the Development and Testing environments.
/// </summary>
internal sealed class LocalOnlyActions(IHostEnvironment environment) : IConfigureOptions<MvcOptions>
{
    public void Configure(MvcOptions options)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            return;
        }

        options.Conventions.Add(new RemoveLocalOnlyActions());
    }

    private sealed class RemoveLocalOnlyActions : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            foreach (var controller in application.Controllers)
            {
                var local = controller.Actions.Where(action => action.Attributes.OfType<LocalOnlyAttribute>().Any()).ToArray();
                foreach (var action in local)
                {
                    controller.Actions.Remove(action);
                }
            }
        }
    }
}
