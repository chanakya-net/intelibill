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

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class CoverageExceptionConsentStore
{

    private static CoverageExceptionConsentEventRecord CreateCoverageExceptionConsentEventRecordForSave(
        Guid id,
        Guid shopId,
        CoverageReplacementExceptionV1 row,
        String leg,
        Guid affiliationId,
        LiveOwner owner,
        Guid key,
        String kind,
        DateTimeOffset now,
        Seats seats) =>
        new CoverageExceptionConsentEventRecord
        {

            Id = id,
            ShopId = shopId,
            AccountId = row.AccountId,
            ExceptionId = row.ExceptionId,
            ProposalRevision = row.ProposalRevision,
            TermsDigest = row.TermsDigest,
            Leg = leg,
            AffiliationRequestId = affiliationId,
            TermId = row.TermId,
            ActorId = owner.ActorId,
            MembershipId = owner.MembershipId,
            AuthorityVersion = owner.Version,
            OperationKey = key,
            Kind = kind,
            RecordedAt = now,
            ExpiresAt = row.ExpiresAt,
            RequestedEarlyStartAt = row.RequestedEarlyStartAt,
            PaidCutoverAt = row.PaidCutoverAt,
            NormalRenewalAt = row.NormalRenewalAt,
            OverlapDisposition = row.OverlapDisposition,
            MemberAllowance = row.MemberAllowance,
            ActiveMembers = (kind == "Accepted" ? (int?)seats.ActiveMembers : null),
            SeatHash = (kind == "Accepted" ? seats.SeatHash : null),
        };
}
