using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Grants;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed partial class CoverageExceptionAcknowledgements
{

    private static PaidSlotHandoffRecord CreatePaidSlotHandoffRecordForRecordSlotHandoff(
        Guid handoffId,
        ApprovalContext row,
        PaidSlotHandoffFacts slot,
        (Guid? CourtesyGrantId, Guid? CourtesyTermId, DateTimeOffset? CourtesyStartsAt) courtesy,
        CoverageExceptionReceiptV1 ack,
        DateTimeOffset now)
    {
        var (courtesyGrantId, courtesyTermId, courtesyStartsAt) = courtesy;
        return new PaidSlotHandoffRecord
        {

            HandoffId = handoffId,
            ExceptionId = row.ExceptionId,
            ApprovalId = row.ApprovalId,
            Generation = row.Generation,
            AccountId = row.AccountId,
            TermId = row.TermId,
            SlotOriginShopId = slot.SlotOriginShopId,
            SlotGeneration = slot.SlotGeneration,
            OutgoingShopId = row.OutgoingShopId,
            OutgoingAffiliationId = row.OutgoingAffiliationId,
            IncomingShopId = row.IncomingShopId,
            IncomingAffiliationId = row.IncomingAffiliationId,
            PreviousStartsAt = slot.PreviousStartsAt,
            CutoverAt = row.PaidCutoverAt,
            OriginalEndsAt = row.NormalRenewalAt,
            CourtesyGrantId = courtesyGrantId,
            CourtesyTermId = courtesyTermId,
            CourtesyStartsAt = courtesyStartsAt,
            ConsumeReceiptEvent = ack.EventId,
            RecordedAt = now,
        };
    }
}
