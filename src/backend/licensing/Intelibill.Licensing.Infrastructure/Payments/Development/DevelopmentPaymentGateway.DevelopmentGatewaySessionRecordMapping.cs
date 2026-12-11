using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Payments.Development;

internal sealed partial class DevelopmentPaymentGateway
{

    private DevelopmentGatewaySessionRecord CreateDevelopmentGatewaySessionRecordForCreateCheckout(
        String reference,
        CheckoutRequest request) =>
        new DevelopmentGatewaySessionRecord
        {

            ProviderOrderReference = reference,
            AccountId = request.AccountId,
            AttemptId = request.AttemptId,
            OrderId = request.OrderId,
            AmountPaise = request.AmountPaise,
            Currency = request.Currency,
            CreatedAt = Now(),
            ProviderAccountId = Pin.ProviderAccountId,
            Environment = Pin.Environment,
            ConfigurationVersion = Pin.ConfigurationVersion,
        };
}
