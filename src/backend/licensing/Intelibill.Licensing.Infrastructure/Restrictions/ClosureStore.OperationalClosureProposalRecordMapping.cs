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

    private static OperationalClosureProposalRecord CreateOperationalClosureProposalRecordForInsertProposal(
        SavedClosureProposal item) =>
        new OperationalClosureProposalRecord
        {

            Id = item.Id,
            AccountId = item.AccountId,
            OperationKey = item.OperationKey,
            ActorId = item.ActorId,
            BillingRevision = item.BillingRevision,
            FinancialTreatment = ShopClosuresV1.FinancialTreatment,
            ScopeDigest = item.ScopeDigest,
            Scope = JsonSerializer.Serialize(item.Targets, EntitlementSnapshotsV1.Json),
            RecordedAt = item.RecordedAt,
            ExpiresAt = item.ExpiresAt,
        };
}
