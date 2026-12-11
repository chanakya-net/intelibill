using System.Globalization;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

public sealed class AccountingAuditActionMapProvider : IAuditDomainEventMapProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditActionMapBuilder builder)
    {
        ConfigureTillSessions(builder);
        ConfigurePostingPeriods(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureTillSessions(AuditActionMapBuilder builder)
    {
        builder.Map<TillSessionOpenedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.TillOpened,
                AuditCategory.Fact,
                new AuditEntityRef("TillSession", e.SessionId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["tillId"] = e.TillId.ToString("D"),
                    ["cashierId"] = e.CashierId.ToString("D"),
                    ["tillName"] = e.TillName,
                    ["businessDate"] = FormatDate(e.BusinessDate),
                    ["openingFloat"] = AuditEventWriter.FormatDecimal(e.OpeningFloat),
                    ["isOverride"] = FormatBool(e.IsOverride),
                })));

        builder.Map<TillCashMovementRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.TillCashMovementRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("TillSession", e.SessionId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["movementId"] = e.MovementId.ToString("D"),
                    ["sequence"] = e.Sequence.ToString(CultureInfo.InvariantCulture),
                    ["purpose"] = e.Purpose,
                    ["signedAmount"] = AuditEventWriter.FormatDecimal(e.SignedAmount),
                    ["reason"] = e.Reason,
                })));

        builder.Map<TillSessionClosedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.TillClosed,
                AuditCategory.Fact,
                new AuditEntityRef("TillSession", e.SessionId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["tillId"] = e.TillId.ToString("D"),
                    ["cashierId"] = e.CashierId.ToString("D"),
                    ["tillName"] = e.TillName,
                    ["businessDate"] = FormatDate(e.BusinessDate),
                    ["openingFloat"] = AuditEventWriter.FormatDecimal(e.OpeningFloat),
                    ["expectedCash"] = AuditEventWriter.FormatDecimal(e.ExpectedCash),
                    ["countedCash"] = AuditEventWriter.FormatDecimal(e.CountedCash),
                    ["variance"] = AuditEventWriter.FormatDecimal(e.Variance),
                    ["isOverdue"] = FormatBool(e.IsOverdue),
                    ["awaitingReview"] = FormatBool(e.AwaitingReview),
                    ["reason"] = e.Reason,
                })));

        builder.Map<TillCloseReviewedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.TillCloseReviewed,
                AuditCategory.Fact,
                new AuditEntityRef("TillSession", e.SessionId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["closeId"] = e.CloseId.ToString("D"),
                    ["reviewId"] = e.ReviewId.ToString("D"),
                    ["variance"] = AuditEventWriter.FormatDecimal(e.Variance),
                    ["reason"] = e.Reason,
                })));
    }

    private static void ConfigurePostingPeriods(AuditActionMapBuilder builder)
    {
        builder.Map<PostingPeriodClosedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PostingPeriodClosed,
                AuditCategory.Settings,
                new AuditEntityRef("PostingPeriod", e.PostingPeriodId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["startDate"] = FormatDate(e.StartDate),
                    ["endDate"] = FormatDate(e.EndDate),
                    ["reason"] = e.Reason,
                })));

        builder.Map<PostingPeriodReopenedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PostingPeriodReopened,
                AuditCategory.Settings,
                new AuditEntityRef("PostingPeriod", e.PostingPeriodId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["startDate"] = FormatDate(e.StartDate),
                    ["endDate"] = FormatDate(e.EndDate),
                    ["reason"] = e.Reason,
                })));
    }

    private static string FormatDate(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatBool(bool value) => value ? "true" : "false";
}
