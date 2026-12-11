using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;

namespace Intelibill.Application.Features.SupplierBills.Queries;

public sealed record PreviewSupplierBillQuery(Guid Actor, Guid Shop, SupplierBillRequest Request);

internal sealed class PreviewSupplierBillQueryValidator : AbstractValidator<PreviewSupplierBillQuery>
{
    public PreviewSupplierBillQueryValidator()
    {
        RuleFor(query => query.Request.Lines)
            .Must(lines => lines is { Count: > 0 and <= SupplierBill.MaxLines } && lines.All(line => line is not null))
            .WithMessage(BillErrors.LinesInvalid.Description)
            .WithErrorCode(BillErrors.LinesInvalid.Code);
    }
}

public sealed class PreviewSupplierBillQueryHandler(
    IShopRepository shops, IBusinessClock clock, SupplierBillDraftLoader loader, IPostingPeriodPolicy periods)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<ErrorOr<SupplierBillDto>> HandleAsync(PreviewSupplierBillQuery query, CancellationToken ct)
    {
        if (await shops.VerifyAsync(query.Actor, query.Shop, ct) is { } denied)
        {
            return denied;
        }

        var shop = await shops.GetByIdAsync(query.Shop, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var now = clock.UtcNow;
        var today = clock.GetBusinessDate(now, shop.BusinessTimeZoneId);
        var date = query.Request.BookingDate ?? today;
        if (date > today || date.Year < 2 || query.Request.SupplierDocumentDate > date)
        {
            return BillErrors.DocumentDateInvalid;
        }

        var loaded = await loader.LoadAsync(shop, query.Request, date, ct);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var booking = loaded.Value;
        var draft = booking.Draft;
        var returnMonth = await periods.PreviewInwardMonthAsync(shop.Id, date, draft.Input.RecipientGstin, ct);
        var preview = SupplierBill.Record(
            booking.Supplier,
            draft.Input with { DocumentTotal = draft.ComputedDocumentTotal, ReturnMonth = returnMonth },
            draft.Lines,
            booking.Original,
            query.Actor,
            now);
        return preview.IsError
            ? preview.Errors
            : new SupplierBillDto(preview.Value, draft.ComputedDocumentTotal == query.Request.DocumentTotal);
    }
#pragma warning restore CA1062
}
