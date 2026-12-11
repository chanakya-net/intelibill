using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstLedger;

public sealed record GetGstOutwardLedgerGapsQuery(
    Guid ShopId,
    Guid UserId,
    string From,
    string To);

public sealed record UndocumentedSaleDto(
    Guid SaleId,
    string InvoiceNumber,
    DateOnly BusinessDate,
    decimal Total,
    SaleSource Source,
    Guid? ReviewIssueId,
    string? ReasonCode);

public sealed record GstOutwardLedgerGapsDto(
    IReadOnlyList<UndocumentedSaleDto> Undocumented,
    int UnprojectedSales);

public sealed class GetGstOutwardLedgerGapsQueryValidator : AbstractValidator<GetGstOutwardLedgerGapsQuery>
{
    private const int MaxMonths = 12;

    public GetGstOutwardLedgerGapsQueryValidator()
    {
        RuleFor(query => query)
            .Must(HasValidPeriodRange)
            .WithErrorCode(Errors.GstLedger.PeriodInvalid.Code)
            .WithMessage(Errors.GstLedger.PeriodInvalid.Description);
    }

    private static bool HasValidPeriodRange(GetGstOutwardLedgerGapsQuery query)
    {
        if (!GstReturnMonth.TryParse(query.From, out var from)
            || !GstReturnMonth.TryParse(query.To, out var to))
        {
            return false;
        }

        return from <= to && from.MonthsUntilInclusive(to) <= MaxMonths;
    }
}

public sealed class GetGstOutwardLedgerGapsQueryHandler(
    IShopRepository shopRepository,
    IGstOutwardLedgerReader ledgerReader)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<GstOutwardLedgerGapsDto>> HandleAsync(
        GetGstOutwardLedgerGapsQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(query.UserId, query.ShopId, cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Shop.AccessDenied;
        }

        if (!GstReturnMonth.TryParse(query.From, out var from)
            || !GstReturnMonth.TryParse(query.To, out var to)
            || from > to
            || from.MonthsUntilInclusive(to) > 12)
        {
            return Errors.GstLedger.PeriodInvalid;
        }

        var gaps = await ledgerReader.ReadGapsAsync(query.ShopId, from, to, cancellationToken);
        var undocumented = gaps.Undocumented
            .Select(sale => new UndocumentedSaleDto(
                sale.SaleId,
                sale.InvoiceNumber,
                sale.BusinessDate,
                sale.Total,
                sale.Source,
                sale.ReviewIssueId,
                sale.ReasonCode))
            .ToArray();

        return new GstOutwardLedgerGapsDto(undocumented, gaps.UnprojectedSales);
    }
#pragma warning restore CA1062
}
