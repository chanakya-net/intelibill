using System.Globalization;
using Intelibill.Application.Common.Audit;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Infrastructure.Licensing;

public sealed partial class EntitlementProjectionStore
{
    private const string LicensingServiceActor = "licensing";

    private IDisposable? BeginLicensingAuditScope() =>
        auditActorScope?.UseService(LicensingServiceActor);

    private void StageEntitlementAuditEvents(
        EntitlementSnapshotV1 snapshot,
        ApplyPlan plan,
        bool nextAccount,
        bool nextShop,
        bool activated,
        DateTimeOffset appliedAt)
    {
        if (auditRecorder is null)
        {
            return;
        }

        var outcome = plan.Reason is null
            ? (nextAccount || nextShop ? "Applied" : "Superseded")
            : "NeedsReview";

        var summary = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["eventId"] = snapshot.EventId.ToString("D"),
            ["accountId"] = snapshot.AccountId.ToString("D"),
            ["outcome"] = outcome,
            ["state"] = snapshot.Shop?.State,
            ["basis"] = snapshot.Shop?.Basis,
            ["shopRevision"] = snapshot.Shop?.Revision.ToString(CultureInfo.InvariantCulture),
            ["accountRevision"] = snapshot.Account?.Revision.ToString(CultureInfo.InvariantCulture),
            ["suspensionMode"] = snapshot.Shop?.Suspension?.Mode,
            ["reason"] = plan.Reason,
        };

        auditRecorder.Stage(new StagedAuditEvent(
            snapshot.ShopId,
            AuditActions.EntitlementApplied,
            AuditCategory.Fact,
            new AuditEntityRef("ShopLicenseState", snapshot.ShopId.ToString("D")),
            Summary: summary));

        if (!activated)
        {
            return;
        }

        var activationSummary = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["accountId"] = snapshot.AccountId.ToString("D"),
            ["activatedAt"] = appliedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            ["trigger"] = "EntitlementSnapshot",
        };

        auditRecorder.Stage(new StagedAuditEvent(
            snapshot.ShopId,
            AuditActions.ShopEnforcementActivated,
            AuditCategory.Settings,
            new AuditEntityRef("ShopLicenseState", snapshot.ShopId.ToString("D")),
            Summary: activationSummary));
    }
}
