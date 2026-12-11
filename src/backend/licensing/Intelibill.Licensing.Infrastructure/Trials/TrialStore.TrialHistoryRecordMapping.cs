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

    private static TrialHistoryRecord CreateTrialHistoryRecordForInsertTrial(TrialHistory trial) =>
        new TrialHistoryRecord
        {

            ShopId = trial.ShopId,
            AccountId = trial.AccountId,
            TermId = trial.TermId,
            EventId = trial.EventId,
            OperationKey = trial.OperationKey,
            ActorId = trial.ActorId,
            MembershipId = trial.MembershipId,
            AuthorityVersion = trial.AuthorityVersion,
            PolicyId = trial.PolicyId,
            PolicyRevision = trial.PolicyRevision,
            TermsVersion = trial.TermsVersion,
            MemberCap = trial.MemberCap,
            AccountTrialCap = trial.AccountTrialCap,
            ActiveMembers = trial.ActiveMembers,
            StartsAt = trial.StartsAt,
            EndsAt = trial.EndsAt,
            AppliedAt = trial.AppliedAt,
            ConsentDigest = trial.ConsentDigest,
            DevelopmentFixture = trial.DevelopmentFixture,
            ComputationVersion = TrialHistory.ComputationVersion,
        };
}
