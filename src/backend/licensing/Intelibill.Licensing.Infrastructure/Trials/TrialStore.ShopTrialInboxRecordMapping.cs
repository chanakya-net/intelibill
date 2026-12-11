using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Trials;

internal sealed partial class TrialStore
{

    private static ShopTrialInboxRecord CreateShopTrialInboxRecordForSave(
        ShopTrialConsentV1 consent,
        TrialAffiliation? affiliation,
        TrialHistory? history,
        TrialDeliveryProof proof,
        ShopTrialDeliveryResultV1 result) =>
        new ShopTrialInboxRecord
        {

            EventId = consent.EventId,
            ShopId = consent.ShopId,
            ActorId = consent.ActorId,
            OperationKey = consent.Acceptance.OperationKey,
            AccountId = affiliation?.AccountId,
            TermId = history?.TermId,
            ReplayId = proof.ReplayId,
            Digest = proof.Digest,
            Status = result.Status,
            Reason = result.Reason,
        };
}
