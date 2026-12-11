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
        CoverageReplacementExceptionV1 row,
        (string Leg, Guid ShopId, Guid AffiliationId) target,
        LiveOwner owner,
        (string Kind, Guid Key, DateTimeOffset Now) decision,
        Seats seats) =>
        new CoverageExceptionConsentEventRecord
        {

            Id = id,
            ShopId = target.ShopId,
            AccountId = row.AccountId,
            ExceptionId = row.ExceptionId,
            ProposalRevision = row.ProposalRevision,
            TermsDigest = row.TermsDigest,
            Leg = target.Leg,
            AffiliationRequestId = target.AffiliationId,
            TermId = row.TermId,
            ActorId = owner.ActorId,
            MembershipId = owner.MembershipId,
            AuthorityVersion = owner.Version,
            OperationKey = decision.Key,
            Kind = decision.Kind,
            RecordedAt = decision.Now,
            ExpiresAt = row.ExpiresAt,
            RequestedEarlyStartAt = row.RequestedEarlyStartAt,
            PaidCutoverAt = row.PaidCutoverAt,
            NormalRenewalAt = row.NormalRenewalAt,
            OverlapDisposition = row.OverlapDisposition,
            MemberAllowance = row.MemberAllowance,
            ActiveMembers = (decision.Kind == "Accepted" ? (int?)seats.ActiveMembers : null),
            SeatHash = (decision.Kind == "Accepted" ? seats.SeatHash : null),
        };
}
