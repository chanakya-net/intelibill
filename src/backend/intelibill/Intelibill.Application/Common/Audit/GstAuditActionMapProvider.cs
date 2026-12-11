using System.Globalization;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

public sealed class GstAuditActionMapProvider : IAuditDomainEventMapProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditActionMapBuilder builder)
    {
        ConfigureGstReturnPeriods(builder);
        ConfigureGstr3bAdjustments(builder);
        ConfigureGstr2bStatements(builder);
        ConfigureGstr2bCases(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureGstReturnPeriods(AuditActionMapBuilder builder)
    {
        builder.Map<GstReturnPreparedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.GstReturnPrepared,
                AuditCategory.Fact,
                new AuditEntityRef("GstReturnPeriod", e.ReturnPeriodId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["gstin"] = e.Gstin,
                    ["returnType"] = e.ReturnType.ToString(),
                    ["periodKind"] = e.PeriodKind.ToString(),
                    ["periodStart"] = FormatDate(e.PeriodStart),
                    ["periodEnd"] = FormatDate(e.PeriodEnd),
                    ["figuresHash"] = e.FiguresHash,
                })));

        builder.Map<GstReturnFiledDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.GstReturnFiled,
                AuditCategory.Fact,
                new AuditEntityRef("GstReturnPeriod", e.ReturnPeriodId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["gstin"] = e.Gstin,
                    ["returnType"] = e.ReturnType.ToString(),
                    ["periodKind"] = e.PeriodKind.ToString(),
                    ["periodStart"] = FormatDate(e.PeriodStart),
                    ["periodEnd"] = FormatDate(e.PeriodEnd),
                    ["arn"] = e.Arn,
                    ["filedOn"] = FormatDate(e.FiledOn),
                    ["figuresHash"] = e.FiguresHash,
                })));

        builder.Map<GstReturnPostingReopenAcknowledgedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.GstReturnPostingReopenAcknowledged,
                AuditCategory.Fact,
                new AuditEntityRef("GstReturnPeriod", e.ReturnPeriodId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["gstin"] = e.Gstin,
                    ["returnType"] = e.ReturnType.ToString(),
                    ["periodStart"] = FormatDate(e.PeriodStart),
                    ["periodEnd"] = FormatDate(e.PeriodEnd),
                    ["arn"] = e.Arn,
                    ["reason"] = e.Reason,
                })));
    }

    private static void ConfigureGstr3bAdjustments(AuditActionMapBuilder builder)
    {
        builder.Map<Gstr3bAdjustmentRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr3bAdjustmentRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr3bAdjustment", e.AdjustmentId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["returnPeriodId"] = e.ReturnPeriodId.ToString("D"),
                    ["row"] = e.Row.ToString(),
                    ["basis"] = e.Basis.ToString(),
                    ["taxableValue"] = FormatOptionalDecimal(e.TaxableValue),
                    ["igst"] = AuditEventWriter.FormatDecimal(e.Igst),
                    ["cgst"] = AuditEventWriter.FormatDecimal(e.Cgst),
                    ["sgst"] = AuditEventWriter.FormatDecimal(e.Sgst),
                    ["cess"] = AuditEventWriter.FormatDecimal(e.Cess),
                    ["reason"] = e.Reason,
                    ["rcmDocumentId"] = e.RcmDocumentId?.ToString("D"),
                })));

        builder.Map<Gstr3bAdjustmentReversedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr3bAdjustmentReversed,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr3bAdjustment", e.ReversalAdjustmentId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["originalAdjustmentId"] = e.OriginalAdjustmentId.ToString("D"),
                    ["returnPeriodId"] = e.ReturnPeriodId.ToString("D"),
                    ["row"] = e.Row.ToString(),
                    ["basis"] = e.Basis.ToString(),
                    ["taxableValue"] = FormatOptionalDecimal(e.TaxableValue),
                    ["igst"] = AuditEventWriter.FormatDecimal(e.Igst),
                    ["cgst"] = AuditEventWriter.FormatDecimal(e.Cgst),
                    ["sgst"] = AuditEventWriter.FormatDecimal(e.Sgst),
                    ["cess"] = AuditEventWriter.FormatDecimal(e.Cess),
                    ["reason"] = e.Reason,
                })));
    }

    private static void ConfigureGstr2bStatements(AuditActionMapBuilder builder)
    {
        builder.Map<Gstr2bStatementImportedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr2bStatementImported,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr2bImport", e.ImportId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["recipientGstin"] = e.RecipientGstin,
                    ["returnPeriod"] = e.ReturnPeriod.ToString(CultureInfo.InvariantCulture),
                    ["importVersion"] = e.ImportVersion.ToString(CultureInfo.InvariantCulture),
                    ["sourceFormat"] = e.SourceFormat.ToString(),
                    ["documentCount"] = e.DocumentCount.ToString(CultureInfo.InvariantCulture),
                    ["totalTaxable"] = AuditEventWriter.FormatDecimal(e.TotalTaxable),
                    ["totalIgst"] = AuditEventWriter.FormatDecimal(e.TotalIgst),
                    ["totalCgst"] = AuditEventWriter.FormatDecimal(e.TotalCgst),
                    ["totalSgst"] = AuditEventWriter.FormatDecimal(e.TotalSgst),
                    ["totalCess"] = AuditEventWriter.FormatDecimal(e.TotalCess),
                    ["contentSha256"] = e.ContentSha256,
                })));

        builder.Map<Gstr2bStatementRematchedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr2bStatementRematched,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr2bImport", e.ImportId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["recipientGstin"] = e.RecipientGstin,
                    ["returnPeriod"] = e.ReturnPeriod.ToString(CultureInfo.InvariantCulture),
                    ["importVersion"] = e.ImportVersion.ToString(CultureInfo.InvariantCulture),
                    ["documentCount"] = e.DocumentCount.ToString(CultureInfo.InvariantCulture),
                })));
    }

    private static void ConfigureGstr2bCases(AuditActionMapBuilder builder)
    {
        builder.Map<Gstr2bMatchCaseResolvedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr2bMatchCaseResolved,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr2bMatchCase", e.CaseId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["recipientGstin"] = e.RecipientGstin,
                    ["returnPeriod"] = e.ReturnPeriod.ToString(CultureInfo.InvariantCulture),
                    ["resolution"] = e.Resolution.ToString(),
                    ["outcome"] = e.Outcome.ToString(),
                    ["linkedSupplierBillId"] = e.LinkedSupplierBillId?.ToString("D"),
                    ["ineligibilityReason"] = e.IneligibilityReason?.ToString(),
                    ["deferredToPeriod"] = e.DeferredToPeriod?.ToString(CultureInfo.InvariantCulture),
                    ["reason"] = e.Reason,
                })));

        builder.Map<Gstr2bMatchCaseSupplierFlaggedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr2bMatchCaseSupplierFlagged,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr2bMatchCase", e.CaseId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["recipientGstin"] = e.RecipientGstin,
                    ["returnPeriod"] = e.ReturnPeriod.ToString(CultureInfo.InvariantCulture),
                    ["outcome"] = e.Outcome.ToString(),
                    ["supplierGstin"] = e.SupplierGstin,
                    ["reason"] = e.Reason,
                })));

        builder.Map<Gstr2bMatchCaseReopenedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.Gstr2bMatchCaseReopened,
                AuditCategory.Fact,
                new AuditEntityRef("Gstr2bMatchCase", e.CaseId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["recipientGstin"] = e.RecipientGstin,
                    ["returnPeriod"] = e.ReturnPeriod.ToString(CultureInfo.InvariantCulture),
                    ["priorResolution"] = e.PriorResolution?.ToString(),
                    ["outcome"] = e.Outcome.ToString(),
                })));
    }

    private static string FormatDate(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? FormatOptionalDecimal(decimal? value) =>
        value.HasValue ? AuditEventWriter.FormatDecimal(value.Value) : null;
}
