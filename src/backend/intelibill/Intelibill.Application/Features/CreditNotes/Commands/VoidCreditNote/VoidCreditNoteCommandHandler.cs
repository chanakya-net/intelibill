using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Normalization;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.CreditNotes.Commands.VoidCreditNote;

public sealed class VoidCreditNoteCommandHandler(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    ICreditNoteRepository creditNoteRepository,
    IUnitOfWork unitOfWork,
    IShopLicenceFence licenceFence,
    ILiveSessionAuthority authority,
    TimeProvider clock)
{
    private static readonly VoidCreditNoteCommandValidator Validator = new();

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Success>> HandleAsync(
        VoidCreditNoteCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return validation.Errors
                .Select(error => Error.Validation(error.ErrorCode, error.ErrorMessage))
                .ToList();
        }

        var authorized = await AuthorizeVoidAsync(command, cancellationToken);
        if (authorized.IsError)
        {
            return authorized.Errors;
        }

        var code = CreditNoteCodeNormalizer.Normalize(command.Code);

        // Held until commit, as redemption holds it, so a void and a redemption of the same note
        // cannot both succeed.
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        var committed = false;
        try
        {
            var licence = await licenceFence.EnterForSessionAsync(authority, command.Session, command.ActorUserId,
                command.ActiveShopId, LicenceAction.SourceCorrection, cancellationToken);
            if (licence.IsError)
            {
                return licence.Errors;
            }

            if (licence.Value.CurrentDecision().EnforcedDenial() is { } denial)
            {
                return denial;
            }

            var creditNote = await creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(
                command.ActiveShopId,
                code,
                cancellationToken);
            if (creditNote is null)
            {
                return Errors.CreditNote.CreditNoteNotFound(command.Code);
            }

            if (licence.Value.CurrentDecision().EnforcedDenial() is { } currentDenial)
            {
                return currentDenial;
            }

            var voidResult = creditNote.Void(command.Reason, clock.GetUtcNow());
            if (voidResult.IsError)
            {
                return voidResult.Errors;
            }

            creditNoteRepository.Update(creditNote);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            committed = true;

            return Result.Success;
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Success>> AuthorizeVoidAsync(
        VoidCreditNoteCommand command,
        CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(command.ActorUserId, cancellationToken);
        if (user is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var shop = await shopRepository.GetByIdAsync(command.ActiveShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var membership = await shopRepository.GetMembershipAsync(command.ActorUserId, command.ActiveShopId, cancellationToken);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (membership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.CreditNote.UserIsNotOwnerOrManager;
        }

        return Result.Success;
    }
}
