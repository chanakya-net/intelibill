using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Unit.Tests.Mvc;

public enum ProbeOrder
{
    Newest,
    Oldest,
}

public sealed record ProbeBody(string Name, [property: Range(1, 5)] int Count);

/// <summary>A body nested as deep as the request makes it.</summary>
public sealed class NestedProbeBody
{
    public NestedProbeBody? Inner { get; init; }

    public int Depth => Inner is null ? 1 : Inner.Depth + 1;
}

/// <summary>
/// One action per supported parameter type, required and nullable, each echoing what it bound. The Minimal API
/// endpoints in <see cref="BindingParityProbes"/> take the same parameters under <c>/minimal</c>.
/// </summary>
// MVC actions are instance methods, and each is named for the type it binds.
#pragma warning disable CA1720, CA1822
[Route("mvc")]
public sealed class BindingParityProbeController : ControllerBase
{
    [HttpGet("guid")] public IResult Guid([FromQuery] Guid value) => BindingParityProbes.Echo(value);
    [HttpGet("guid-or-null")] public IResult GuidOrNull([FromQuery] Guid? value) => BindingParityProbes.Echo(value);
    [HttpGet("int")] public IResult Int([FromQuery] int value) => BindingParityProbes.Echo(value);
    [HttpGet("int-or-null")] public IResult IntOrNull([FromQuery] int? value) => BindingParityProbes.Echo(value);
    [HttpGet("int-or-default")] public IResult IntOrDefault([FromQuery] int value = 20) => BindingParityProbes.Echo(value);
    [HttpGet("long")] public IResult Long([FromQuery] long value) => BindingParityProbes.Echo(value);
    [HttpGet("long-or-null")] public IResult LongOrNull([FromQuery] long? value) => BindingParityProbes.Echo(value);
    [HttpGet("bool")] public IResult Bool([FromQuery] bool value) => BindingParityProbes.Echo(value);
    [HttpGet("bool-or-null")] public IResult BoolOrNull([FromQuery] bool? value) => BindingParityProbes.Echo(value);
    [HttpGet("decimal")] public IResult Decimal([FromQuery] decimal value) => BindingParityProbes.Echo(value);
    [HttpGet("decimal-or-null")] public IResult DecimalOrNull([FromQuery] decimal? value) => BindingParityProbes.Echo(value);
    [HttpGet("datetime")] public IResult DateTime([FromQuery] DateTime value) => BindingParityProbes.Echo(value);
    [HttpGet("datetime-or-null")] public IResult DateTimeOrNull([FromQuery] DateTime? value) => BindingParityProbes.Echo(value);
    [HttpGet("offset")] public IResult Offset([FromQuery] DateTimeOffset value) => BindingParityProbes.Echo(value);
    [HttpGet("offset-or-null")] public IResult OffsetOrNull([FromQuery] DateTimeOffset? value) => BindingParityProbes.Echo(value);
    [HttpGet("date")] public IResult Date([FromQuery] DateOnly value) => BindingParityProbes.Echo(value);
    [HttpGet("date-or-null")] public IResult DateOrNull([FromQuery] DateOnly? value) => BindingParityProbes.Echo(value);
    [HttpGet("timespan")] public IResult TimeSpan([FromQuery] TimeSpan value) => BindingParityProbes.Echo(value);
    [HttpGet("timespan-or-null")] public IResult TimeSpanOrNull([FromQuery] TimeSpan? value) => BindingParityProbes.Echo(value);
    [HttpGet("enum")] public IResult Enum([FromQuery] ProbeOrder value) => BindingParityProbes.Echo(value);
    [HttpGet("enum-or-null")] public IResult EnumOrNull([FromQuery] ProbeOrder? value) => BindingParityProbes.Echo(value);
    [HttpGet("string")] public IResult String([FromQuery] string value) => BindingParityProbes.Echo(value);
    [HttpGet("string-or-null")] public IResult StringOrNull([FromQuery] string? value) => BindingParityProbes.Echo(value);
    [HttpGet("header")] public IResult Header([FromHeader(Name = "X-Probe")] int? value) => BindingParityProbes.Echo(value);
    [HttpGet("named")] public IResult Named([FromQuery(Name = "v")] Guid? value) => BindingParityProbes.Echo(value);

    [HttpGet("route/{value}")]
    public IResult Route([FromRoute] Guid value) => BindingParityProbes.Echo(value);

    [HttpGet("route-and-query/{account:guid}")]
    public IResult RouteAndQuery([FromRoute] Guid account, [FromQuery] Guid? after) =>
        BindingParityProbes.Echo($"{account}/{after}");

    [Authorize]
    [HttpGet("authorized")]
    public IResult Authorized([FromQuery] Guid? value) => BindingParityProbes.Echo(value);

#pragma warning disable CA1062 // An explicit null guard on body would change exception behavior.
    [HttpPost("body")]
    [Consumes("application/json")]
    public IResult Body([FromBody] ProbeBody body) => BindingParityProbes.Echo($"{body.Name}/{body.Count}");
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on body would change exception behavior.
    [Authorize]
    [HttpPost("authorized-body")]
    [Consumes("application/json")]
    public IResult AuthorizedBody([FromBody] ProbeBody body) => BindingParityProbes.Echo($"{body.Name}/{body.Count}");
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on body would change exception behavior.
    [HttpPost("nested-body")]
    [Consumes("application/json")]
    public IResult NestedBody([FromBody] NestedProbeBody body) => BindingParityProbes.Echo(body.Depth);
#pragma warning restore CA1062
}
#pragma warning restore CA1720, CA1822

internal static class BindingParityProbes
{
    internal static IResult Echo<T>(T value) => Results.Text(value switch
    {
        null => "null",
        System.DateTime instant => instant.ToString("O", CultureInfo.InvariantCulture) + "|" + instant.Kind,
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    });

    internal static void Map(WebApplication app)
    {
        var minimal = app.MapGroup("/minimal");
        minimal.MapGet("/culture", () => Echo(CultureInfo.CurrentCulture.Name));
        minimal.MapGet("/guid", (Guid value) => Echo(value));
        minimal.MapGet("/guid-or-null", (Guid? value) => Echo(value));
        minimal.MapGet("/int", (int value) => Echo(value));
        minimal.MapGet("/int-or-null", (int? value) => Echo(value));
        minimal.MapGet("/int-or-default", IntOrDefault);
        minimal.MapGet("/long", (long value) => Echo(value));
        minimal.MapGet("/long-or-null", (long? value) => Echo(value));
        minimal.MapGet("/bool", (bool value) => Echo(value));
        minimal.MapGet("/bool-or-null", (bool? value) => Echo(value));
        minimal.MapGet("/decimal", (decimal value) => Echo(value));
        minimal.MapGet("/decimal-or-null", (decimal? value) => Echo(value));
        minimal.MapGet("/datetime", (DateTime value) => Echo(value));
        minimal.MapGet("/datetime-or-null", (DateTime? value) => Echo(value));
        minimal.MapGet("/offset", (DateTimeOffset value) => Echo(value));
        minimal.MapGet("/offset-or-null", (DateTimeOffset? value) => Echo(value));
        minimal.MapGet("/date", (DateOnly value) => Echo(value));
        minimal.MapGet("/date-or-null", (DateOnly? value) => Echo(value));
        minimal.MapGet("/timespan", (TimeSpan value) => Echo(value));
        minimal.MapGet("/timespan-or-null", (TimeSpan? value) => Echo(value));
        minimal.MapGet("/enum", (ProbeOrder value) => Echo(value));
        minimal.MapGet("/enum-or-null", (ProbeOrder? value) => Echo(value));
        minimal.MapGet("/string", (string value) => Echo(value));
        minimal.MapGet("/string-or-null", (string? value) => Echo(value));
        minimal.MapGet("/header", ([FromHeader(Name = "X-Probe")] int? value) => Echo(value));
        minimal.MapGet("/named", ([FromQuery(Name = "v")] Guid? value) => Echo(value));
        minimal.MapGet("/route/{value}", (Guid value) => Echo(value));
        minimal.MapGet("/route-and-query/{account:guid}", (Guid account, Guid? after) => Echo($"{account}/{after}"));
        minimal.MapGet("/authorized", (Guid? value) => Echo(value)).RequireAuthorization();
        minimal.MapPost("/body", (ProbeBody body) => Echo($"{body.Name}/{body.Count}"));
        minimal.MapPost("/authorized-body", (ProbeBody body) => Echo($"{body.Name}/{body.Count}")).RequireAuthorization();
        minimal.MapPost("/nested-body", (NestedProbeBody body) => Echo(body.Depth));
    }

    private static IResult IntOrDefault(int value = 20) => Echo(value);
}
