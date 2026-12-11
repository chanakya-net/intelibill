using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{

    private static PaymentRestorationHoldRecord CreatePaymentRestorationHoldRecordForRecordRestorationHold(
        Guid account,
        Guid order,
        Guid? attempt,
        Guid? receipt,
        DateTimeOffset effectiveAt,
        PaymentRestorationEvidence evidence) =>
        new PaymentRestorationHoldRecord
        {

            AccountId = account,
            OrderId = order,
            AttemptId = attempt,
            ManualReceiptId = receipt,
            EffectiveAt = effectiveAt,
            HeldAt = evidence.At,
            AccountRevision = evidence.Head?.Revision,
            Restriction = evidence.Head?.Restriction,
            UpstreamVerifiedAt = evidence.Head?.UpstreamVerifiedAt,
        };
}
