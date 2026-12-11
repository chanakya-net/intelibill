using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed record GetGstr3bWorksheetQuery(Guid ShopId, Guid ActorUserId, Gstr3bPeriod Period);

public sealed class GetGstr3bWorksheetQueryHandler(Gstr3bWorksheetService worksheet)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public Task<ErrorOr<Gstr3bWorksheetDto>> HandleAsync(GetGstr3bWorksheetQuery query, CancellationToken ct) =>
        worksheet.GetAsync(query.ShopId, query.ActorUserId, query.Period, ct);
#pragma warning restore CA1062
}

public sealed class Gstr3bWorksheetService(Gstr3bAccess access, IGstr3bSourceReader sources, Gstr3bWorksheetBuilder builder)
{
    public async Task<ErrorOr<Gstr3bWorksheetDto>> GetAsync(Guid shopId, Guid actorUserId, Gstr3bPeriod period, CancellationToken ct)
    {
        var target = await access.ResolveAsync(shopId, actorUserId, period, ct);
        if (target.IsError)
        {
            return target.Errors;
        }

        var key = target.Value;
        var source = await sources.ReadAsync(key, ct);
        var current = Gstr3bSnapshot.WithHash(builder.Build(source));
        var record = source.Period;
        var status = record?.Status ?? GstReturnStatus.Open;
        var prepared = Gstr3bSnapshot.Read(record?.PreparedFiguresJson, record?.PreparedHash);
        var filed = Gstr3bSnapshot.Read(record?.FiledFiguresJson, record?.FiledHash);
        var periodEnded = key.PeriodEnd < source.Today;
        return new Gstr3bWorksheetDto(key.Gstin, period.ToString(), key.PeriodStart, key.PeriodEnd, status.ToString(),
            current, prepared, filed, record?.PreparedHash, record?.FiledHash,
            filed is not null && filed.FiguresHash != current.FiguresHash,
            periodEnded && status != GstReturnStatus.Filed,
            periodEnded && status == GstReturnStatus.Prepared && record?.PreparedHash == current.FiguresHash);
    }
}

public sealed class Gstr3bFiguresSource(IGstr3bSourceReader sources, Gstr3bWorksheetBuilder builder) : IGstReturnFiguresSource
{
    public GstReturnType Type => GstReturnType.Gstr3b;

    public async Task<ErrorOr<GstReturnFigures>> ComputeAsync(GstReturnPeriodKey key, CancellationToken cancellationToken)
    {
        var source = await sources.ReadAsync(key, cancellationToken);
        return Gstr3bSnapshot.Freeze(builder.Build(source));
    }
}

internal static class Gstr3bSnapshot
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static Gstr3bFiguresDto WithHash(Gstr3bFiguresDto figures) => figures with { FiguresHash = Freeze(figures).Hash };

    public static GstReturnFigures Freeze(Gstr3bFiguresDto figures)
    {
        var json = JsonSerializer.Serialize(figures with { FiguresHash = string.Empty }, Options);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        return new GstReturnFigures(json, hash);
    }

    public static Gstr3bFiguresDto? Read(string? json, string? hash)
    {
        if (json is null || hash is null)
        {
            return null;
        }

        var figures = JsonSerializer.Deserialize<Gstr3bFiguresDto>(json, Options);
        return figures is null ? null : figures with { FiguresHash = hash };
    }
}
