using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class CheckoutOrderStore
{

    private static CheckoutOrderRecord CreateCheckoutOrderRecordForSave(
        CheckoutQuoteV1 q,
        Guid actor,
        Guid key,
        String requestHash,
        Guid replay) =>
        new CheckoutOrderRecord
        {

            AccountId = q.AccountId,
            OrderId = q.OrderId,
            ActorId = actor,
            OperationKey = key,
            RequestHash = requestHash,
            ReplayId = replay,
            TermId = q.TermId,
            QuoteRevision = q.Revision,
            AmountPaise = q.AmountPaise,
            ShopCount = q.ShopCount,
            ShopHash = q.ShopHash,
            SnapshotHash = q.SnapshotHash,
            CreatedAt = q.CreatedAt,
            ExpiresAt = q.ExpiresAt,
            Snapshot = JsonSerializer.Serialize(q, Json),
        };
}
