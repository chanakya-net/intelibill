using FluentValidation;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Audit.Queries.ListRecentAuditEvents;

public sealed record ListRecentAuditEventsQuery(
    Guid ShopId,
    Guid ActorUserId,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Action = null,
    string? EntityType = null,
    string? EntityId = null,
    Guid? FilterActorUserId = null,
    string? Cursor = null,
    int Limit = 50);

public sealed class ListRecentAuditEventsQueryValidator : AbstractValidator<ListRecentAuditEventsQuery>
{
    public const int MaxLimit = 100;

    public ListRecentAuditEventsQueryValidator()
    {
        RuleFor(x => x.ShopId)
            .NotEmpty();

        RuleFor(x => x.ActorUserId)
            .NotEmpty();

        RuleFor(x => x.Limit)
            .InclusiveBetween(1, MaxLimit);

        RuleFor(x => x.Cursor)
            .Must(cursor => string.IsNullOrWhiteSpace(cursor) || AuditCursor.TryParse(cursor, out _))
            .WithErrorCode(Errors.Audit.InvalidCursor.Code)
            .WithMessage(Errors.Audit.InvalidCursor.Description);

        RuleFor(x => x)
            .Must(x => !x.From.HasValue || !x.To.HasValue || x.From.Value <= x.To.Value)
            .WithErrorCode(Errors.Audit.InvalidDateRange.Code)
            .WithMessage(Errors.Audit.InvalidDateRange.Description);
    }
}
