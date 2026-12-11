using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace Intelibill.Licensing.Api.Mvc;

/// <summary>
/// Binds a <c>[FromRoute]</c>, <c>[FromQuery]</c> or <c>[FromHeader]</c> parameter as a Minimal API endpoint did, so
/// a route moved to a controller accepts and refuses the same values: repeated values are joined with commas (so a
/// repeated typed value fails), a missing value is refused unless the parameter is nullable or has a default, and
/// the text is parsed by <see cref="MinimalApiValueParser"/>. A refusal is a model state error, which
/// <see cref="MinimalApiBindingParityFilter"/> answers before the action runs.
/// </summary>
internal sealed class MinimalApiValueBinder : IModelBinder
{
    private static readonly ConcurrentDictionary<ParameterInfo, (bool Optional, object? Default)> Shapes = new();

    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);
        var parameter = FindParameter(bindingContext);
        var key = bindingContext.BinderModelName ?? parameter.Name!;
        var text = ReadText(bindingContext.HttpContext.Request, bindingContext.BindingSource, key);
        var (optional, fallback) = Shapes.GetOrAdd(parameter, Shape);
        if (text is null && optional)
        {
            bindingContext.Result = ModelBindingResult.Success(fallback);
        }
        else if (text is not null && MinimalApiValueParser.TryParse(parameter.ParameterType, text, out var value))
        {
            bindingContext.Result = ModelBindingResult.Success(value);
        }
        else
        {
            Refuse(bindingContext, key);
        }

        return Task.CompletedTask;
    }

    private static ParameterInfo FindParameter(ModelBindingContext bindingContext) =>
        bindingContext.ActionContext.ActionDescriptor.Parameters
            .OfType<ControllerParameterDescriptor>()
            .Single(descriptor => descriptor.Name == bindingContext.ModelMetadata.ParameterName)
            .ParameterInfo;

    // The same source a Minimal API parameter reads, converted to text the same way (StringValues joins with commas).
    private static string? ReadText(HttpRequest request, BindingSource? source, string key)
    {
        if (source == BindingSource.Path)
        {
            return request.RouteValues[key]?.ToString();
        }

        return source == BindingSource.Query ? (string?)request.Query[key] : (string?)request.Headers[key];
    }

    private static (bool Optional, object? Default) Shape(ParameterInfo parameter)
    {
        if (parameter.HasDefaultValue)
        {
            return (true, parameter.DefaultValue ?? DefaultOf(parameter.ParameterType));
        }

        var nullability = new NullabilityInfoContext().Create(parameter);
        return (nullability.ReadState != NullabilityState.NotNull, null);
    }

    private static object? DefaultOf(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;

    private static void Refuse(ModelBindingContext bindingContext, string key)
    {
        bindingContext.ModelState.TryAddModelError(key, "The value could not be bound.");
        bindingContext.Result = ModelBindingResult.Failed();
    }
}

/// <summary>Uses <see cref="MinimalApiValueBinder"/> for every route, query or header parameter of a supported type.</summary>
internal sealed class MinimalApiValueBinderProvider : IModelBinderProvider
{
    private static readonly MinimalApiValueBinder Binder = new();

    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var source = context.BindingInfo.BindingSource;
        var bindsValue = source == BindingSource.Path || source == BindingSource.Query || source == BindingSource.Header;
        return bindsValue && context.Metadata.MetadataKind == ModelMetadataKind.Parameter
            && MinimalApiValueParser.Supports(context.Metadata.ModelType)
            ? Binder
            : null;
    }
}
