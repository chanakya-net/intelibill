using System.Net;
using System.Net.Http.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class BillingInvitationTests
{
    [Fact]
    public async Task MemberName_IsSharedWithinAccountAndOwnedByTheMember()
    {
        await using var host = await StartAsync();
        var owner = await host.SignInAsync();
        var named = await host.SignInAsync();
        var stranger = await host.SignInAsync();
        var account = await CreateAccountAsync(owner.Client);
        var members = $"/api/billing/accounts/{account:D}/members";

        using var issue = await IssueAsync(owner.Client, account, named.Email);
        Assert.Equal(HttpStatusCode.Accepted, issue.StatusCode);
        var invitation = Assert.Single(await InboxAsync(named.Client)).GetProperty("invitationId").GetGuid();
        using var accepted = await named.Client.PostAsJsonAsync(Path($"/api/billing/invitations/{invitation:D}/accept"),
            new { expectedInvitationRevision = 1, displayName = "  Shared Name  " });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using var roster = await owner.Client.GetAsync(Path(members));
        var manager = Assert.Single((await JsonAsync(roster)).GetProperty("members").EnumerateArray(),
            row => row.GetProperty("role").GetString() == "Manager");
        Assert.Equal("Shared Name", manager.GetProperty("displayName").GetString());
        var reference = manager.GetProperty("reference").GetString();
        Assert.Matches("^MEM-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", reference!);
        Assert.DoesNotContain(named.Email, manager.GetRawText(), StringComparison.OrdinalIgnoreCase);

        using var denied = await stranger.Client.PostAsJsonAsync(Path(members + "/me/name"), new { displayName = "Spoofed" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var ownEdit = await named.Client.PostAsJsonAsync(Path(members + "/me/name"), new { displayName = "New Name" });
        Assert.Equal(HttpStatusCode.OK, ownEdit.StatusCode);
        Assert.Equal(reference, (await JsonAsync(ownEdit)).GetProperty("reference").GetString());

        using var found = await owner.Client.PostAsJsonAsync(Path(members + "/lookup"),
            new { recipientKind = "email", recipient = named.Email });
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        var member = (await JsonAsync(found)).GetProperty("member");
        Assert.Equal("New Name", member.GetProperty("displayName").GetString());
        Assert.Equal(reference, member.GetProperty("reference").GetString());

        using var deniedLookup = await named.Client.PostAsJsonAsync(Path(members + "/lookup"),
            new { recipientKind = "email", recipient = named.Email });
        Assert.Equal(HttpStatusCode.Forbidden, deniedLookup.StatusCode);

        using var missing = await owner.Client.PostAsJsonAsync(Path(members + "/lookup"),
            new { recipientKind = "email", recipient = stranger.Email });
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonAsync(missing)).GetProperty("member").ValueKind);
    }
}
