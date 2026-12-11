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

    private static VerifiedPaymentRecord CreateVerifiedPaymentRecordForRecordVerified(
        StoredPaymentAttempt attempt,
        PaymentObservation p,
        DateTimeOffset at) =>
        new VerifiedPaymentRecord
        {

            AttemptId = attempt.AttemptId,
            AccountId = attempt.AccountId,
            OrderId = attempt.OrderId,
            ProviderId = p.Pin.ProviderId,
            ProviderAccountId = p.Pin.ProviderAccountId,
            Environment = p.Pin.Environment,
            ConfigurationVersion = p.Pin.ConfigurationVersion,
            ProviderPaymentReference = p.ProviderPaymentReference!,
            AmountPaise = p.AmountPaise,
            Currency = p.Currency,
            CapturedAt = p.CapturedAt ?? at,
            VerifiedAt = at,
            CaptureTimeBasis = (p.CapturedAt is null ? "ObservedAtVerification" : "ProviderCapture"),
        };
}
