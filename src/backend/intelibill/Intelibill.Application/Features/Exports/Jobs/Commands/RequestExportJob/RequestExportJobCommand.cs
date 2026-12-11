using System.Text.Json;
using ErrorOr;
using FluentValidation;
using FluentValidation.Results;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Jobs.Commands.RequestExportJob;

public sealed record RequestExportJobCommand(
    Guid ShopId,
    Guid ActorUserId,
    string OperationKey,
    ExportJobKind Kind,
    JsonElement Parameters);

public sealed class RequestExportJobCommandValidator : AbstractValidator<RequestExportJobCommand>
{
    public RequestExportJobCommandValidator()
    {
        RuleFor(x => x.ShopId)
            .NotEmpty();

        RuleFor(x => x.ActorUserId)
            .NotEmpty();

        RuleFor(x => x.OperationKey)
            .Must(BeValidOperationKey)
            .WithErrorCode(Errors.ExportJob.OperationKeyRequired.Code)
            .WithMessage(Errors.ExportJob.OperationKeyRequired.Description);

        RuleFor(x => x.Kind)
            .Must(Enum.IsDefined)
            .WithErrorCode(Errors.ExportJob.UnsupportedKind.Code)
            .WithMessage(Errors.ExportJob.UnsupportedKind.Description);

        RuleFor(x => x)
            .Custom(ValidateParameters);
    }

    private static bool BeValidOperationKey(string? operationKey)
    {
        if (string.IsNullOrWhiteSpace(operationKey))
        {
            return false;
        }

        var trimmed = operationKey.Trim();
        return trimmed.Length <= ExportJob.MaxOperationKeyLength;
    }

    private static void ValidateParameters(
        RequestExportJobCommand command,
        ValidationContext<RequestExportJobCommand> context)
    {
        if (!Enum.IsDefined(command.Kind))
        {
            return;
        }

        if (ExportJobParameterValidator.Validate(command.Kind, command.Parameters) is not { } error)
        {
            return;
        }

        context.AddFailure(new ValidationFailure(nameof(command.Parameters), error.Description)
        {
            ErrorCode = error.Code,
        });
    }
}

public sealed class RequestExportJobCommandHandler(
    IShopRepository shopRepository,
    IExportJobRepository exportJobRepository,
    IUnitOfWork unitOfWork,
    IExportJobWakeupSignal wakeupSignal,
    IExportJobLimitPolicy limitPolicy,
    IAuditRecorder auditRecorder,
    TimeProvider clock)
{
    private const string OperationKeyConstraintName = "ux_export_jobs_shop_id_operation_key";

#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ExportJobDto>> HandleAsync(
        RequestExportJobCommand command,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeRequesterAsync(command.ActorUserId, command.ShopId, command.Kind, cancellationToken) is { } denial)
        {
            return denial;
        }

        var now = clock.GetUtcNow();
        var operationKey = command.OperationKey.Trim();
        var canonicalParams = ExportJobParameterValidator.Canonicalize(command.Parameters);

        var existing = await exportJobRepository.GetByOperationKeyAsync(command.ShopId, operationKey, cancellationToken);
        if (existing is not null)
        {
            return ResolveExistingReplay(existing, command.Kind, canonicalParams, now);
        }

        var maxActive = limitPolicy.MaxActiveJobsPerShop;
        if (await exportJobRepository.CountActiveForShopAsync(command.ShopId, cancellationToken) >= maxActive)
        {
            return Errors.ExportJob.ActiveJobLimitReached(maxActive);
        }

        var job = ExportJob.Queue(
            command.ShopId,
            command.Kind,
            operationKey,
            canonicalParams,
            command.ActorUserId,
            now);

        try
        {
            await exportJobRepository.AddAsync(job, cancellationToken);
            var auditAction = job.Kind == ExportJobKind.AuditSearch
                ? AuditActions.AuditSearchRequested
                : AuditActions.ExportJobRequested;
            auditRecorder.Stage(new StagedAuditEvent(
                job.ShopId,
                auditAction,
                AuditCategory.Fact,
                new AuditEntityRef("ExportJob", job.Id.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["exportKind"] = job.Kind.ToString(),
                    ["jobId"] = job.Id.ToString("D"),
                }));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, OperationKeyConstraintName))
        {
            return await ResolveRacedOperationAsync(command.ShopId, operationKey, command.Kind, canonicalParams, now, cancellationToken);
        }

        await wakeupSignal.NotifyQueuedAsync(job.ShopId, job.Id, cancellationToken);
        return ExportJobMapper.ToDto(job, now);
    }
#pragma warning restore CA1062

    private async Task<Error?> AuthorizeRequesterAsync(
        Guid actorUserId,
        Guid shopId,
        ExportJobKind kind,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(actorUserId, shopId, cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (kind == ExportJobKind.AuditSearch)
        {
            return role == ShopRole.Owner ? null : Errors.Audit.OwnerOnly;
        }

        return role is ShopRole.Owner or ShopRole.Manager
            ? null
            : Errors.Export.UserIsNotOwnerOrManager;
    }

    private async Task<ErrorOr<ExportJobDto>> ResolveRacedOperationAsync(
        Guid shopId,
        string operationKey,
        ExportJobKind kind,
        string canonicalParams,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        unitOfWork.ClearChanges();
        var raced = await exportJobRepository.GetByOperationKeyAsync(shopId, operationKey, cancellationToken);
        return raced is null
            ? Errors.ExportJob.OperationKeyConflict
            : ResolveExistingReplay(raced, kind, canonicalParams, now);
    }

    private static ErrorOr<ExportJobDto> ResolveExistingReplay(
        ExportJob existing,
        ExportJobKind kind,
        string canonicalParams,
        DateTimeOffset now)
    {
        var storedCanonical = ExportJobParameterValidator.CanonicalizeJson(existing.ParametersJson);
        if (existing.Kind == kind
            && string.Equals(storedCanonical, canonicalParams, StringComparison.Ordinal))
        {
            return ExportJobMapper.ToDto(existing, now);
        }

        return Errors.ExportJob.OperationKeyConflict;
    }
}
