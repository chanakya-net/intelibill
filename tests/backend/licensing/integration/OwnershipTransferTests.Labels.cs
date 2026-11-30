using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class OwnershipTransferTests
{
    [Fact]
    public async Task PreviewNamesStayFrozenAndAreSharedOnlyWithMembersOfThisAccount()
    {
        await using var host = await StartAsync();
        var owner = await host.SignInAsync();
        var manager = await host.SignInAsync();
        var other = await host.SignInAsync();
        var account = await CreateAccountAsync(owner.Client);
        var members = $"/api/billing/accounts/{account:D}/members";
        using var savedName = await owner.Client.PostAsJsonAsync(Path(members + "/me/name"), new { displayName = "Shared Store Owner" });
        Assert.Equal(HttpStatusCode.OK, savedName.StatusCode);
        var ownerReference = (await JsonAsync(savedName)).GetProperty("reference").GetString();

        using var invited = await owner.Client.PostAsJsonAsync(Path($"/api/billing/accounts/{account:D}/invitations"),
            new { operationKey = Guid.NewGuid(), expectedOwnerRevision = 1, recipientKind = "email", recipient = manager.Email });
        Assert.Equal(HttpStatusCode.Accepted, invited.StatusCode);
        var invitations = await manager.Client.GetFromJsonAsync<JsonElement>(Path("/api/billing/invitations"));
        var invitation = Assert.Single(invitations.GetProperty("invitations").EnumerateArray()).GetProperty("invitationId").GetGuid();
        using var accepted = await manager.Client.PostAsJsonAsync(Path($"/api/billing/invitations/{invitation:D}/accept"),
            new { expectedInvitationRevision = 1 });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var memberReview = await ProposeAsync(owner.Client, account, manager.Client, manager.Email);
        var outsiderReview = await ProposeAsync(owner.Client, account, other.Client, other.Email);
        using var renamed = await owner.Client.PostAsJsonAsync(Path(members + "/me/name"), new { displayName = "Changed Later" });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var known = await manager.Client.GetFromJsonAsync<JsonElement>(Path($"/api/billing/ownership-transfers/{memberReview:D}"));
        Assert.Equal(ownerReference, known.GetProperty("ownerReference").GetString());
        Assert.Equal("Shared Store Owner", known.GetProperty("ownerDisplayName").GetString());

        var foreign = await other.Client.GetFromJsonAsync<JsonElement>(Path($"/api/billing/ownership-transfers/{outsiderReview:D}"));
        Assert.Equal(JsonValueKind.Null, foreign.GetProperty("ownerReference").ValueKind);
        Assert.Equal(JsonValueKind.Null, foreign.GetProperty("ownerDisplayName").ValueKind);
        Assert.DoesNotContain(owner.Email, foreign.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }
}
