using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Data;

namespace Intelibill.Licensing.Infrastructure.Trials;

internal sealed partial class TrialExtensionStore
{

    private static TrialExtensionRecord CreateTrialExtensionRecordForSave(
        TrialExtensionResultV1 item,
        DateTimeOffset previousEnd,
        DateTimeOffset newEnd) =>
        new TrialExtensionRecord
        {

            ExtensionId = item.ExtensionId,
            AccountId = item.AccountId,
            ShopId = item.ShopId,
            TermId = item.TermId,
            Revision = item.ExtendedVersion,
            PreviousEndsAt = previousEnd,
            EndsAt = newEnd,
            RecordedAt = item.RecordedAt,
            PolicyVersion = item.PolicyVersion,
        };
}
