namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ProviderIdentityContractTests
{
    private const string InvitationsPath = "/api/admin/invitations";
    private const string AcceptancePath = "/api/admin/auth/invitation";
    private const string InviteePassword = "Fixture-golden-invitee-0001";

    [Fact]
    public async Task Invitations_answer_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderInvitations");
        await using var console = await StartAsync();
        using var owner = await console.OwnerAsync();

        var csrf = await TokenAsync(goldens, "owner context", owner, InvitationsPath + "/context");
        await MatchAsync(goldens, "invite", await PostAsync(owner, InvitationsPath, csrf, new { email = AuditHistoryTests.Invitee }));
        await MatchAsync(goldens, "invite existing administrator", await PostAsync(owner, InvitationsPath, csrf,
            new { email = OwnerEmail }));

        using var invitee = console.Browser();
        var acceptance = await TokenAsync(goldens, "acceptance context", invitee, AcceptancePath + "/context");
        var token = console.Mailer.Token;
        await MatchAsync(goldens, "accept with another email", await PostAsync(invitee, AcceptancePath + "/accept", acceptance,
            new { invitationToken = token, email = "someone.else@example.test", password = InviteePassword }));
        var accept = new { invitationToken = token, email = AuditHistoryTests.Invitee, password = InviteePassword };
        await MatchAsync(goldens, "accept", await PostAsync(invitee, AcceptancePath + "/accept", acceptance, accept));
        await MatchAsync(goldens, "accept replayed", await PostAsync(invitee, AcceptancePath + "/accept", acceptance, accept));

        // Invitation management needs MFA from the last five minutes; the session itself is still live.
        console.Clock.Advance(TimeSpan.FromMinutes(5));
        await MatchAsync(goldens, "owner context without recent mfa", await owner.SendAsync(HttpMethod.Get, InvitationsPath + "/context"));
        await MatchAsync(goldens, "invite without recent mfa", await PostAsync(owner, InvitationsPath, csrf,
            new { email = "later.invitee@example.test" }));
    }
}
