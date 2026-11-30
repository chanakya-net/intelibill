using System.Text.Json.Serialization;

namespace Intelibill.Shared.Contracts.V1;

public static class BillingInvitationsV1
{
    public const string OwnerCheck = "billing.invitation.owner-check";
    public const string Issue = "billing.invitation.issue";
    public const string Inbox = "billing.invitation.inbox";
    public const string Proof = "billing.invitation.proof";
    public const string Accept = "billing.invitation.accept";
    public const string Roster = "billing.member.list";
    public const string EditMemberName = "billing.member.name";
    public const string LookupMember = "billing.member.lookup";
    public const int MaximumDisplayNameLength = 80;
    public const string RemoveMember = "billing.member.remove";
    public const int MaximumRemovalBodyBytes = 4096;
    public const int MaximumRemovalReasonLength = 500;

    public const string InboxPath = MerchantBillingDelegationV1.InternalPrefix + "/invitations";
    public const string AccountRoute = MerchantBillingDelegationV1.AccountsPath + "/{accountId:guid}";
    public const int MaximumRequestBytes = 2048;
    public const int MaximumResponseBytes = 100_000;
    public const int PageSize = 100;
    public const int TokenLength = 86;

    public static string AccountInvitations(Guid accountId) => $"{MerchantBillingDelegationV1.AccountsPath}/{accountId:D}/invitations";
    public static string Members(Guid accountId, Guid? after) => after is { } cursor
        ? $"{MerchantBillingDelegationV1.AccountsPath}/{accountId:D}/members/after/{cursor:D}"
        : $"{MerchantBillingDelegationV1.AccountsPath}/{accountId:D}/members";
    public static string MemberName(Guid accountId) => Members(accountId, null) + "/me/name";
    public static string MemberLookup(Guid accountId) => Members(accountId, null) + "/lookup";

    public static bool TryNormalizeDisplayName(string? value, out string? displayName)
    {
        displayName = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return displayName is null ||
            displayName.Length <= MaximumDisplayNameLength && MerchantBillingDelegationV1.NormalizeAccountName(displayName) == displayName;
    }

    public static string MemberRemoval(Guid accountId, Guid memberId) => $"{Members(accountId, null)}/{memberId:D}/remove";
    public static string Invitation(Guid invitationId, string action) => $"{InboxPath}/{invitationId:D}/{action}";
    public static string InboxPage(Guid? after) => after is { } cursor ? $"{InboxPath}/after/{cursor:D}" : InboxPath;
}

public sealed record IssueBillingInvitationV1(
    [property: JsonPropertyName("operationKey")] Guid OperationKey,
    [property: JsonPropertyName("ownerRevision")] int OwnerRevision,
    [property: JsonPropertyName("invitedActorId")] Guid? InvitedActorId,
    [property: JsonPropertyName("requestSha256")] string RequestSha256);

public sealed record BillingInvitationAcknowledgementV1(Guid OperationKey);
public sealed record BillingOwnerRevisionV1(int OwnerRevision);

public sealed record BillingInvitationV1(Guid InvitationId, Guid AccountId, string AccountName,
    int Revision, DateTimeOffset ExpiresAt);

public sealed record BillingInvitationInboxV1(BillingInvitationV1[] Invitations, Guid? NextCursor);

public sealed record BillingInvitationProofV1(string Token, int Revision)
{
    public override string ToString() => "[REDACTED]";
}

public sealed record AcceptBillingInvitationV1(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("expectedInvitationRevision")] int ExpectedInvitationRevision,
    [property: JsonPropertyName("displayName")] string? DisplayName = null)
{
    public override string ToString() => "[REDACTED]";
}

public sealed record BillingMemberV1(Guid MemberId, string Role, int Revision, bool IsCurrent, string Reference, string? DisplayName);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditBillingMemberNameV1([property: JsonPropertyName("displayName")] string? DisplayName)
{
    public override string ToString() => "[REDACTED]";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LookupBillingMemberV1([property: JsonPropertyName("actorId")] Guid? ActorId);

public sealed record BillingMemberLookupV1(BillingMemberV1? Member);
public sealed record BillingRosterV1(string AccountName, BillingMemberV1[] Members, Guid? NextCursor, int? OwnerRevision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RemoveBillingManagerV1(
    [property: JsonPropertyName("operationKey")] Guid OperationKey,
    [property: JsonPropertyName("expectedVersion")] int ExpectedVersion,
    [property: JsonPropertyName("reason")] string? Reason)
{
    public override string ToString() => "[REDACTED]";
}

public sealed record BillingManagerRemovalV1(Guid AccountId, Guid MemberId, Guid OperationKey,
    string Status, int Revision, DateTimeOffset RemovedAt);
