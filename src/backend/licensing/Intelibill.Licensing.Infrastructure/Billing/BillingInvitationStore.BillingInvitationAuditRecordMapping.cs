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

    private static BillingInvitationAuditRecord CreateBillingInvitationAuditRecordForAudit(
        Guid invitation,
        Guid account,
        (Guid Actor, Guid RequestId, DateTimeOffset At) operation,
        String action,
        Int32 revision,
        Guid? member)
    {
        var (actor, requestId, at) = operation;
        return new BillingInvitationAuditRecord
        {

            InvitationId = invitation,
            AccountId = account,
            ActorId = actor,
            RequestId = requestId,
            OccurredAt = at,
            Action = action,
            InvitationRevision = revision,
            MemberId = member,
        };
    }
}
