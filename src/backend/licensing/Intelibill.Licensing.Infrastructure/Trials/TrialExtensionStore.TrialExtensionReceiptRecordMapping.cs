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

    private static TrialExtensionReceiptRecord CreateTrialExtensionReceiptRecordForSave(
        TrialExtensionResultV1 item,
        TrialExtensionReceipt receipt) =>
        new TrialExtensionReceiptRecord
        {

            ExtensionId = item.ExtensionId,
            AccountId = item.AccountId,
            ShopId = item.ShopId,
            OperationKey = item.OperationKey,
            AdminId = receipt.AdminId,
            SessionId = receipt.SessionId,
            ShopName = item.ShopName,
            Reason = item.Reason,
            ReviewReference = item.ReviewReference,
            PayloadDigest = receipt.PayloadDigest,
            SourceHash = item.SourceHash,
            ExpectedVersion = item.CurrentVersion,
            AccountTrialCapReached = item.AccountTrialCapReached,
        };
}
