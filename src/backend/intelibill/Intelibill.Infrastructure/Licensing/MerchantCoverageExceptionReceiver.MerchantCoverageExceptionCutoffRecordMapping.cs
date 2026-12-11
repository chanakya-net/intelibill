using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Data;
using System.Globalization;
using System.Text.Json;

namespace Intelibill.Infrastructure.Licensing;

internal sealed partial class MerchantCoverageExceptionReceiver
{

    private static MerchantCoverageExceptionCutoffRecord CreateMerchantCoverageExceptionCutoffRecordForDecide(
        CoverageExceptionCommandV1 c,
        DateTimeOffset now) =>
        new MerchantCoverageExceptionCutoffRecord
        {

            ExceptionId = c.ExceptionId,
            Generation = c.Generation,
            AccountId = c.AccountId,
            TermId = c.TermId,
            ShopId = c.OutgoingShopId,
            AffiliationRequestId = c.OutgoingAffiliationId,
            CutoffAt = c.PaidCutoverAt,
            DecisionEventId = c.EventId,
            RecordedAt = now,
        };
}
