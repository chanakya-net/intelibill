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

    private static PaymentFulfilmentRecord CreatePaymentFulfilmentRecordForSavePaidTerm(
        PaymentFulfilment f,
        PaidTerm term) =>
        new PaymentFulfilmentRecord
        {

            AccountId = f.AccountId,
            OrderId = f.OrderId,
            AttemptId = f.Attempt?.AttemptId,
            ManualReceiptId = f.ManualReceiptId,
            TermId = term.TermId,
            PolicyVersion = PaymentFulfilmentPolicy.Version,
            FulfilledAt = f.At,
            PredecessorTermId = f.Renewal?.PredecessorTermId,
            PaymentEffectiveAt = f.Renewal?.PaymentEffectiveAt,
            GraceDaysIncluded = f.Renewal?.GraceDaysIncluded,
            RenewalPolicyVersion = (f.Renewal is null ? null : RenewalPolicy.Version),
            PlanSwitchAt = (f.PlanSwitch is null ? null : (DateTimeOffset?)term.StartsAt),
        };
}
