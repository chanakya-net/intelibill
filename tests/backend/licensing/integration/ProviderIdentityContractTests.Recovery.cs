using System.Security.Cryptography;
using System.Text;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ProviderIdentityContractTests
{
    private const string RecoveryPath = "/api/admin/auth/recovery";
    private const string ResetsPath = "/api/admin/recovery/resets";

    [Fact]
    public async Task Reviewed_reset_answers_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderRecovery");
        await using var console = await StartAsync();
        using var owner = await console.OwnerAsync();
        await EnrollInviteeAsync(console, owner);
        var csrf = await CatalogueAdminFixture.ProofAsync(owner);

        using var review = await owner.SendAsync(HttpMethod.Post, ResetsPath,
            AdminRecoveryTests.ReviewedReset(AuditHistoryTests.Invitee), csrf);
        using var issued = System.Text.Json.JsonDocument.Parse(await review.Content.ReadAsStringAsync());
        var resetToken = issued.RootElement.GetProperty("resetToken").GetString();
        await goldens.MatchAsync("review", await WireResponseSnapshot.CaptureAsync(review, StabilizeResetToken));
        using var invitee = console.Browser();
        var proof = await CatalogueAdminFixture.ProofAsync(invitee);
        var redeem = new { email = AuditHistoryTests.Invitee, password = AuditHistoryTests.InviteePassword, resetToken };
        await MatchAsync(goldens, "reset", await invitee.SendAsync(HttpMethod.Post, RecoveryPath + "/reset", redeem, proof));
        await MatchAsync(goldens, "reset replayed", await invitee.SendAsync(HttpMethod.Post, RecoveryPath + "/reset", redeem, proof));

        console.Clock.Advance(TimeSpan.FromMinutes(5));
        await MatchAsync(goldens, "review without recent mfa", await owner.SendAsync(HttpMethod.Post, ResetsPath,
            AdminRecoveryTests.ReviewedReset(AuditHistoryTests.Invitee), csrf));
    }

    [Fact]
    public async Task Recovery_codes_and_continuation_answer_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderRecovery");
        await using var console = await StartAsync();
        using var recovering = console.Browser();
        var proof = await CatalogueAdminFixture.ProofAsync(recovering);
        Task<HttpResponseMessage> PostAsync(string route, object body) =>
            recovering.SendAsync(HttpMethod.Post, RecoveryPath + route, body, proof);

        await MatchAsync(goldens, "code refused", await PostAsync("/code",
            new { email = OwnerEmail, password = "Wrong-password-0000", recoveryCode = console.Codes[0] }));
        await MatchAsync(goldens, "code", await PostAsync("/code",
            new { email = OwnerEmail, password = console.Password, recoveryCode = console.Codes[0] }));

        var final = await LeaveOneCodeAsync(console, console.Codes[1]);
        var continuationKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("golden-continuation")));
        await MatchAsync(goldens, "final code without continuation", await PostAsync("/code",
            new { email = OwnerEmail, password = console.Password, recoveryCode = final }));
        await MatchAsync(goldens, "final code", await PostAsync("/code",
            new { email = OwnerEmail, password = console.Password, recoveryCode = final, continuationKey }));
        await MatchAsync(goldens, "continue", await PostAsync("/continue",
            new { email = OwnerEmail, password = console.Password, continuationKey }));
        // Five redemptions in this window used the account's recovery budget.
        await MatchAsync(goldens, "recovery throttled", await PostAsync("/continue",
            new { email = OwnerEmail, password = console.Password, continuationKey }));
    }

    private static async Task EnrollInviteeAsync(ProviderConsole console, SessionRefreshCookieBrowser owner)
    {
        await AuditHistoryTests.IssueAsync(owner, AuditHistoryTests.Invitee);
        using var enrollment = AuditHistoryTests.EnrollmentClient(console.Api);
        using var accepted = await AuditHistoryTests.AcceptAsync(enrollment, console.Mailer.Token);
        Assert.Equal(System.Net.HttpStatusCode.OK, accepted.StatusCode);
        await AuditHistoryTests.CompleteEnrollmentAsync(enrollment, console.Clock);
    }

    /// <summary>Marks every recovery code but <paramref name="code"/> used, so it becomes the owner's final one.</summary>
    private static async Task<string> LeaveOneCodeAsync(ProviderConsole console, string code)
    {
        var adminId = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(console.Runtime, "SELECT id FROM admin_identities"))!;
        var digest = RecoveryCodeDigest(console.Settings, adminId, code);
        await LicensingPostgreSqlFixture.ExecuteAsync(console.Runtime, $"""
            UPDATE admin_recovery_codes SET consumed_at = CURRENT_TIMESTAMP WHERE digest <> '{digest}';
            """);
        return code;
    }

    /// <summary>The stored digest of a recovery code under the fixture key, as the MFA key ring derives it.</summary>
    private static string RecoveryCodeDigest(Dictionary<string, string?> settings, Guid adminId, string code)
    {
        var root = Convert.FromBase64String(settings["AdminMfa:Keys:fixture"]!);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, root, 32, info: "intelibill-admin/recovery-hmac/v1"u8.ToArray());
        var normalized = code.Replace("-", "", StringComparison.Ordinal);
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes($"{adminId:N}:{normalized}")));
    }
}
