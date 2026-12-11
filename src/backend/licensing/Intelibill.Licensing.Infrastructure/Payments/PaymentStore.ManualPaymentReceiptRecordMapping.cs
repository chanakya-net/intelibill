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

    private static ManualPaymentReceiptRecord CreateManualPaymentReceiptRecordForSaveManual(
        ManualPaymentReceipt receipt,
        (Guid Account, Guid Order) target,
        AdminSessionCaller caller,
        String protectedPayload,
        String digest,
        ConfirmManualPayment command)
    {
        var (account, order) = target;
        return new ManualPaymentReceiptRecord
        {

            ReceiptId = receipt.ReceiptId,
            AccountId = account,
            OrderId = order,
            OperationKey = receipt.OperationKey,
            AdminId = caller.AdminId,
            SessionId = caller.SessionId,
            MfaVerifiedAt = receipt.MfaVerifiedAt,
            ReceivedAt = receipt.ReceivedAt,
            VerifiedAt = receipt.VerifiedAt,
            AmountPaise = receipt.AmountPaise,
            Currency = receipt.Currency,
            ReceivingAccountId = receipt.ReceivingAccountId,
            ConfigurationVersion = receipt.ConfigurationVersion,
            EvidencePolicyVersion = receipt.EvidencePolicyVersion,
            Environment = receipt.Environment,
            ReviewReason = receipt.ReviewReason,
            TermId = receipt.TermId,
            ProtectedPayload = protectedPayload,
            ReferenceDigest = digest,
            QuoteRevision = command.ExpectedRevision,
            SnapshotHash = command.SnapshotHash,
        };
    }
}
