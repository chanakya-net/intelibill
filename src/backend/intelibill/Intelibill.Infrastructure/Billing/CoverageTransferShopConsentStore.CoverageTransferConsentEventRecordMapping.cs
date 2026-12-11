using ErrorOr;
using Intelibill.Application.Features.Billing;
using static Intelibill.Infrastructure.Billing.ShopAffiliationConsentStore;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Records;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Owner = Intelibill.Infrastructure.Billing.ShopAffiliationConsentStore.LiveOwner;
using System.Text.Json;
using static Intelibill.Shared.Contracts.V1.CoverageTransfersV1;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class CoverageTransferShopConsentStore
{

    private static CoverageTransferConsentEventRecord CreateCoverageTransferConsentEventRecordForSave(
        Guid id,
        CoverageTransferOwnerTermsV1 terms,
        LiveOwner owner,
        (Guid Key, string Hash) operation,
        (string Kind, int Generation) decision,
        DateTimeOffset now) =>
        new CoverageTransferConsentEventRecord
        {

            Id = id,
            ShopId = terms.Transfer.ShopId,
            AccountId = terms.Transfer.SourceAccountId,
            DestinationAccountId = terms.Transfer.DestinationAccountId,
            TransferId = terms.Transfer.TransferId,
            ProposalRevision = terms.Transfer.ProposalRevision,
            TermsDigest = terms.Transfer.TermsDigest,
            AffiliationRequestId = terms.SourceAffiliationId,
            ActorId = owner.ActorId,
            MembershipId = owner.MembershipId,
            AuthorityVersion = owner.Version,
            OperationKey = operation.Key,
            RequestHash = operation.Hash,
            Generation = decision.Generation,
            Kind = decision.Kind,
            RecordedAt = now,
        };
}
