using System.Globalization;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Features.Auth.DTOs;

namespace Intelibill.Application.Features.Auth.Services;

internal sealed partial class AuthSessionService
{
    private void StageSignedIn(
        Guid userId,
        Guid sessionId,
        CredentialKind credential,
        Guid? activeShopId,
        string? activeShopRole)
    {
        if (identityAudit is null)
        {
            return;
        }

        var summary = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["credentialKind"] = credential.ToString(),
            ["activeShopId"] = activeShopId?.ToString("D"),
        };

        identityAudit.Stage(new StagedIdentityAuditEvent(
            userId,
            AuditActions.UserSignedIn,
            AuditCategory.Access,
            new AuditEntityRef("AuthSession", sessionId.ToString("D")),
            Summary: summary,
            ActorOverride: new AuditActor(AuditActorKind.User, userId, activeShopRole, null)));
    }

    private void StageSignedOut(Guid userId, Guid sessionId)
    {
        identityAudit?.Stage(new StagedIdentityAuditEvent(
            userId,
            AuditActions.UserSignedOut,
            AuditCategory.Access,
            new AuditEntityRef("AuthSession", sessionId.ToString("D")),
            Summary: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["reason"] = "signed-out",
            },
            ActorOverride: new AuditActor(AuditActorKind.User, userId, null, null)));
    }

    private void StageShopSwitched(
        Guid userId,
        Guid sessionId,
        Guid? previousShopId,
        Guid? targetShopId,
        string? targetRole,
        long scopeVersion)
    {
        if (identityAudit is null)
        {
            return;
        }

        var summary = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["mode"] = "active-session",
            ["previousShopId"] = previousShopId?.ToString("D"),
            ["targetShopId"] = targetShopId?.ToString("D"),
            ["scopeVersion"] = scopeVersion.ToString(CultureInfo.InvariantCulture),
        };

        identityAudit.Stage(new StagedIdentityAuditEvent(
            userId,
            AuditActions.ShopSwitched,
            AuditCategory.Access,
            new AuditEntityRef("AuthSession", sessionId.ToString("D")),
            Summary: summary,
            ActorOverride: new AuditActor(AuditActorKind.User, userId, targetRole, null)));
    }

    private void StageSessionRevoked(
        Guid userId,
        (string EntityType, Guid EntityId) entity,
        string scope,
        string reason,
        int? revokedCount = null,
        AuditActor? actorOverride = null)
    {
        var (entityType, entityId) = entity;

        if (identityAudit is null)
        {
            return;
        }

        var summary = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["scope"] = scope,
            ["reason"] = reason,
            ["revokedCount"] = revokedCount?.ToString(CultureInfo.InvariantCulture),
        };

        identityAudit.Stage(new StagedIdentityAuditEvent(
            userId,
            AuditActions.SessionRevoked,
            AuditCategory.Access,
            new AuditEntityRef(entityType, entityId.ToString("D")),
            Summary: summary,
            ActorOverride: actorOverride ?? new AuditActor(AuditActorKind.User, userId, null, null)));
    }
}
