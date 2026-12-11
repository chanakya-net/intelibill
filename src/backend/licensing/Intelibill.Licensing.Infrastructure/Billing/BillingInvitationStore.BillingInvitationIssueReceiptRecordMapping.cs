using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingInvitationStore
{

    private static BillingInvitationIssueReceiptRecord CreateBillingInvitationIssueReceiptRecordForIssue(
        Guid account,
        Guid actor,
        IssueBillingInvitationV1 request,
        Byte[] hash) =>
        new BillingInvitationIssueReceiptRecord
        {

            AccountId = account,
            ActorId = actor,
            OperationKey = request.OperationKey,
            RequestHash = hash,
        };
}
