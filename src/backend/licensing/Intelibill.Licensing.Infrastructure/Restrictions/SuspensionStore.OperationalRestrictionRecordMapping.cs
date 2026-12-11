using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class SuspensionStore
{

    private static OperationalRestrictionRecord CreateOperationalRestrictionRecordForSave(
        SavedSuspension saved) =>
        new OperationalRestrictionRecord
        {

            Id = saved.Id,
            AccountId = saved.AccountId,
            ShopId = saved.ShopId,
            Version = saved.Version,
            Mode = saved.Mode,
            EffectiveAt = saved.EffectiveAt,
            CustomerExplanation = saved.CustomerExplanation,
            InternalReason = saved.InternalReason,
            ReviewReference = saved.ReviewReference,
            ActorId = saved.ActorId,
            SessionId = saved.SessionId,
            RecordedAt = saved.RecordedAt,
            OperationKey = saved.OperationKey,
            PayloadDigest = saved.PayloadDigest,
        };
}
