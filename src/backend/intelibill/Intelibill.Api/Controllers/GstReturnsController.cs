using System.Globalization;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Queries.ExportGstr1;
using Intelibill.Application.Features.GstReturns.Gstr1.Queries.GetGstr1Summary;
using Intelibill.Application.Features.GstReturns.Periods.Commands.FileGstReturn;
using Intelibill.Application.Features.GstReturns.Periods.Commands.PrepareGstReturn;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriod;
using Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriods;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

/// <summary>
/// GST return periods (<c>GSTR-1</c>, <c>IFF</c>, <c>GSTR-3B</c>): fiscal-year overview, period detail
/// with immutable audit events, and owner-only prepare and file transitions.
/// </summary>
[ApiController]
[Route("api/gst-returns")]
[Authorize]
public sealed class GstReturnsController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    /// <param name="fiscalYear">Start year of the Indian fiscal year (2026 = Apr 2026–Mar 2027); current FY when omitted.</param>
    [HttpGet("periods")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetPeriods(
        [FromQuery] int? fiscalYear,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<GstReturnPeriodsOverviewDto>>(
            new GetGstReturnPeriodsQuery(ActiveShopId!.Value, UserId!.Value, fiscalYear ?? 0),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    /// <param name="returnType">One of <c>gstr1</c>, <c>iff</c> or <c>gstr3b</c>.</param>
    /// <param name="period">First month of the return period, written <c>yyyy-MM</c>.</param>
    [HttpGet("{returnType}/{period}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetPeriod(
        string returnType,
        string period,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (!TryParseReturnType(returnType, out var parsedType))
        {
            return new List<Error> { Errors.GstReturn.ReturnTypeInvalid }.ToProblemResult();
        }

        if (!TryParseMonth(period, out var periodStart))
        {
            return new List<Error> { Errors.GstReturn.PeriodInvalid }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<GstReturnPeriodDetailDto>>(
            new GetGstReturnPeriodQuery(ActiveShopId!.Value, UserId!.Value, parsedType, periodStart),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    /// <param name="returnType">One of <c>gstr1</c> or <c>iff</c>.</param>
    /// <param name="period">First month of the return period, written <c>yyyy-MM</c>.</param>
    [HttpGet("{returnType}/{period}/gstr1")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.ReportViewed, "Report", ReportKind = "Gstr1Summary")]
    public async Task<IActionResult> GetGstr1Summary(
        string returnType,
        string period,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (!TryParseGstr1ReturnType(returnType, out var parsedType))
        {
            return new List<Error> { Errors.GstReturn.ReturnTypeInvalid }.ToProblemResult();
        }

        if (!TryParseMonth(period, out var periodStart))
        {
            return new List<Error> { Errors.GstReturn.PeriodInvalid }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr1SummaryDto>>(
            new GetGstr1SummaryQuery(ActiveShopId!.Value, UserId!.Value, parsedType, periodStart),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    /// <param name="returnType">One of <c>gstr1</c> or <c>iff</c>.</param>
    /// <param name="period">First month of the return period, written <c>yyyy-MM</c>.</param>
    /// <param name="format"><c>json</c> (GSTN offline tool) or <c>xlsx</c> (Excel template).</param>
    [HttpGet("{returnType}/{period}/gstr1/export")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.GstReturnFileDownloaded, "GstReturn", ExportKind = "Gstr1")]
    public async Task<IActionResult> ExportGstr1(
        string returnType,
        string period,
        [FromQuery] string format = "json",
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (!TryParseGstr1ReturnType(returnType, out var parsedType))
        {
            return new List<Error> { Errors.GstReturn.ReturnTypeInvalid }.ToProblemResult();
        }

        if (!TryParseMonth(period, out var periodStart))
        {
            return new List<Error> { Errors.GstReturn.PeriodInvalid }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr1ExportResult>>(
            new ExportGstr1Query(ActiveShopId!.Value, UserId!.Value, parsedType, periodStart, format),
            cancellationToken);

        if (result.IsError)
        {
            return result.Errors.ToProblemResult();
        }

        var export = result.Value;
        Response.Headers["X-Gst-Figures-Hash"] = export.FiguresHash;
        return File(export.Content, export.ContentType, export.FileName);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    /// <param name="returnType">One of <c>gstr1</c>, <c>iff</c> or <c>gstr3b</c>.</param>
    /// <param name="period">First month of the return period, written <c>yyyy-MM</c>.</param>
    [HttpPost("{returnType}/{period}/prepare")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Prepare(
        string returnType,
        string period,
        [FromBody] PrepareGstReturnRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (!TryParseReturnType(returnType, out var parsedType))
        {
            return new List<Error> { Errors.GstReturn.ReturnTypeInvalid }.ToProblemResult();
        }

        if (!TryParseMonth(period, out var periodStart))
        {
            return new List<Error> { Errors.GstReturn.PeriodInvalid }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<GstReturnPeriodDetailDto>>(
            new PrepareGstReturnCommand(
                ActiveShopId!.Value,
                UserId!.Value,
                parsedType,
                periodStart,
                request.ExpectedHash ?? string.Empty,
                request.OperationKey ?? string.Empty,
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    /// <param name="returnType">One of <c>gstr1</c>, <c>iff</c> or <c>gstr3b</c>.</param>
    /// <param name="period">First month of the return period, written <c>yyyy-MM</c>.</param>
    [HttpPost("{returnType}/{period}/file")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> File(
        string returnType,
        string period,
        [FromBody] FileGstReturnRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (!TryParseReturnType(returnType, out var parsedType))
        {
            return new List<Error> { Errors.GstReturn.ReturnTypeInvalid }.ToProblemResult();
        }

        if (!TryParseMonth(period, out var periodStart))
        {
            return new List<Error> { Errors.GstReturn.PeriodInvalid }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<GstReturnPeriodDetailDto>>(
            new FileGstReturnCommand(
                ActiveShopId!.Value,
                UserId!.Value,
                parsedType,
                periodStart,
                request.ExpectedHash ?? string.Empty,
                request.Arn ?? string.Empty,
                request.FiledOn,
                request.OperationKey ?? string.Empty,
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    private static bool TryParseGstr1ReturnType(string value, out GstReturnType returnType)
    {
        if (TryParseReturnType(value, out returnType)
            && returnType is GstReturnType.Gstr1 or GstReturnType.Iff)
        {
            return true;
        }

        returnType = default;
        return false;
    }

    private static bool TryParseReturnType(string value, out GstReturnType returnType)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "gstr1":
                returnType = GstReturnType.Gstr1;
                return true;
            case "iff":
                returnType = GstReturnType.Iff;
                return true;
            case "gstr3b":
                returnType = GstReturnType.Gstr3b;
                return true;
            default:
                returnType = default;
                return false;
        }
    }

    private static bool TryParseMonth(string value, out DateOnly start)
    {
        start = default;
        if (value is null || value.Length != 7 || value[4] != '-')
        {
            return false;
        }

        return DateOnly.TryParseExact(
            $"{value}-01",
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out start);
    }
}

public sealed record PrepareGstReturnRequest(string? ExpectedHash, string? OperationKey);

public sealed record FileGstReturnRequest(
    string? ExpectedHash,
    string? Arn,
    DateOnly FiledOn,
    string? OperationKey);
