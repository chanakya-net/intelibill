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

    private static SubscriptionCoverageTermRecord CreateSubscriptionCoverageTermRecordForInsertTrial(
        TrialHistory trial) =>
        new SubscriptionCoverageTermRecord
        {

            TermId = trial.TermId,
            AccountId = trial.AccountId,
            Mode = "Independent",
            Capacity = 1,
            StartsAt = trial.StartsAt,
            EndsAt = trial.EndsAt,
        };
}
