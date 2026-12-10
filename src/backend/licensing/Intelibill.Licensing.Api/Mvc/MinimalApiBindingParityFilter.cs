using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Api.Mvc;

/// <summary>
/// Answers a request whose parameters failed to bind the way a Minimal API endpoint did, after authentication and
/// authorization and before the action body (and so before any gate or dispatch in it): 415 when no formatter reads
/// the body's media type, otherwise 400, both with no body. Where Minimal API throws instead
/// (<see cref="RouteHandlerOptions.ThrowOnBadRequest"/>, on in Development), this throws the same exception type for
/// the safe error middleware. Never MVC's automatic 400, which writes its own problem body and echoes input.
/// </summary>
internal sealed class MinimalApiBindingParityFilter(IOptions<RouteHandlerOptions> routeHandlers) : IActionFilter
{
    /// <summary>Before MVC's own <c>UnsupportedContentTypeFilter</c> (-3000), so this filter answers 415 as well.</summary>
    internal const int Order = -3001;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Not IsValid: it looks only 32 levels down, and a JSON body's error is recorded under its path.
        if (context.ModelState.ErrorCount == 0)
            return;

        var status = HasUnsupportedMediaType(context.ModelState)
            ? StatusCodes.Status415UnsupportedMediaType
            : StatusCodes.Status400BadRequest;
        if (routeHandlers.Value.ThrowOnBadRequest)
            throw new BadHttpRequestException("The request could not be bound.", status);
        context.Result = new StatusCodeResult(status);
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    private static bool HasUnsupportedMediaType(ModelStateDictionary modelState) =>
        modelState.Values.SelectMany(entry => entry.Errors).Any(error => error.Exception is UnsupportedContentTypeException);
}

/// <summary>
/// MVC validates bound models (data annotations, and non-nullable reference types as required) after binding; a
/// Minimal API endpoint never did. Licensing validates in its handlers, so controllers skip MVC validation.
/// </summary>
internal sealed class SkipModelValidation : IObjectModelValidator
{
    public void Validate(ActionContext actionContext, ValidationStateDictionary? validationState, string prefix, object? model)
    {
    }
}
