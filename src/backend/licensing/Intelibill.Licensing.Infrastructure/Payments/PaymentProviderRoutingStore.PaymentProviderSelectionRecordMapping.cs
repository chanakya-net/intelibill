using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Payments.Razorpay;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentProviderRoutingStore
{

    private static PaymentProviderSelectionRecord CreatePaymentProviderSelectionRecordForSaveBootstrap(
        PaymentProviderSelection bootstrap,
        String pin,
        TimeProvider clock) =>
        new PaymentProviderSelectionRecord
        {

            Revision = 1,
            ProfileId = bootstrap.ProfileId!,
            Pin = pin,
            Provenance = "DeploymentConfiguration",
            Reason = "Legacy configuration bootstrap",
            SelectedAt = clock.GetUtcNow(),
        };
}
