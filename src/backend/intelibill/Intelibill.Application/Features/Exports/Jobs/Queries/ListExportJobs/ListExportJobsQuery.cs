using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Jobs.Queries.ListExportJobs;

public sealed record ListExportJobsQuery(
    Guid ShopId,
    Guid ActorUserId,
    int Limit = 25,
    string? Cursor = null,
    ExportJobState? State = null,
    ExportJobKind? Kind = null);

public sealed class ListExportJobsQueryValidator : AbstractValidator<ListExportJobsQuery>
{
    public ListExportJobsQueryValidator()
    {
        RuleFor(x => x.ShopId)
            .NotEmpty();

        RuleFor(x => x.ActorUserId)
            .NotEmpty();

        RuleFor(x => x.Limit)
            .InclusiveBetween(1, 100)
            .WithErrorCode(Errors.ExportJob.InvalidParameters.Code)
            .WithMessage("Limit must be between 1 and 100.");

        RuleFor(x => x.State)
            .Must(state => !state.HasValue || Enum.IsDefined(state.Value))
            .WithErrorCode(Errors.ExportJob.InvalidParameters.Code)
            .WithMessage("Export job state filter is invalid.");

        RuleFor(x => x.Kind)
            .Must(kind => !kind.HasValue || Enum.IsDefined(kind.Value))
            .WithErrorCode(Errors.ExportJob.UnsupportedKind.Code)
            .WithMessage(Errors.ExportJob.UnsupportedKind.Description);

        RuleFor(x => x.Cursor)
            .Must(cursor => string.IsNullOrWhiteSpace(cursor) || ExportJobCursor.TryParse(cursor) is not null)
            .WithErrorCode(Errors.ExportJob.InvalidParameters.Code)
            .WithMessage("Cursor is invalid.");
    }
}

public sealed class ListExportJobsQueryHandler(
    IShopRepository shopRepository,
    IExportJobRepository exportJobRepository,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ExportJobListResponse>> HandleAsync(
        ListExportJobsQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(
            query.ActorUserId,
            query.ShopId,
            cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Export.UserIsNotOwnerOrManager;
        }

        if (query.Kind == ExportJobKind.AuditSearch && role != ShopRole.Owner)
        {
            return Errors.Audit.OwnerOnly;
        }

        var parsedCursor = ExportJobCursor.TryParse(query.Cursor);
        var (items, hasMore) = await exportJobRepository.ListForShopAsync(
            query.ShopId,
            query.State,
            query.Kind,
            parsedCursor?.CreatedAt,
            parsedCursor?.Id,
            query.Limit,
            cancellationToken);

        var now = clock.GetUtcNow();
        var visibleItems = role == ShopRole.Owner
            ? items
            : items.Where(job => job.Kind != ExportJobKind.AuditSearch).ToList();
        var dtos = visibleItems.Select(job => ExportJobMapper.ToDto(job, now)).ToList();
        var nextCursor = hasMore && items.Count > 0
            ? ExportJobCursor.Encode(items[^1])
            : null;

        return new ExportJobListResponse(dtos, nextCursor);
    }
#pragma warning restore CA1062
}
