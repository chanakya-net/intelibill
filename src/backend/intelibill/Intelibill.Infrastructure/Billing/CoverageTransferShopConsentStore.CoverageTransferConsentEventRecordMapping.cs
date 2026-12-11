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
        CoverageTransferV1 t,
        CoverageTransferOwnerTermsV1 terms,
        LiveOwner owner,
        Guid key,
        String hash,
        Int32 generation,
        String kind,
        DateTimeOffset now) =>
        new CoverageTransferConsentEventRecord
        {

            Id = id,
            ShopId = t.ShopId,
            AccountId = t.SourceAccountId,
            DestinationAccountId = t.DestinationAccountId,
            TransferId = t.TransferId,
            ProposalRevision = t.ProposalRevision,
            TermsDigest = t.TermsDigest,
            AffiliationRequestId = terms.SourceAffiliationId,
            ActorId = owner.ActorId,
            MembershipId = owner.MembershipId,
            AuthorityVersion = owner.Version,
            OperationKey = key,
            RequestHash = hash,
            Generation = generation,
            Kind = kind,
            RecordedAt = now,
        };
}
