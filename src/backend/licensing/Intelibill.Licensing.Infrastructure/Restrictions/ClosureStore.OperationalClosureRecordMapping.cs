using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{

    private static OperationalClosureRecord CreateOperationalClosureRecordForSave(
        SavedClosure saved) =>
        new OperationalClosureRecord
        {

            Id = saved.Id,
            AccountId = saved.AccountId,
            ActorId = saved.ActorId,
            ShopId = saved.ShopId,
            OperationKey = saved.OperationKey,
            RequestDigest = saved.RequestDigest,
            FinancialTreatment = ShopClosuresV1.FinancialTreatment,
            RecordedAt = saved.RecordedAt,
        };
}
