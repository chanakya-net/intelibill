using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Provider identity messages carry passwords, authenticator and recovery codes, proofs, tokens and credential digests.
/// Each one, built with a secret in every member that can hold one, prints only its type name, so no log, span or audit
/// row that names the message can carry the secret.
/// </summary>
public sealed class IdentityMessageTextTests
{
    private const string Secret = "identity-secret-canary";
    private static readonly AdminSessionCaller Caller = new(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch);
    private static readonly ProviderActor Actor = new(Guid.NewGuid(), DateTimeOffset.UnixEpoch, Caller);

    private static readonly Dictionary<string, Func<object>> Messages = new(StringComparer.Ordinal)
    {
        [nameof(SignInAdminCommand)] = () => new SignInAdminCommand(Secret, Secret, Secret),
        [nameof(RefreshAdminSessionCommand)] = () => new RefreshAdminSessionCommand(Secret),
        [nameof(SignOutAdminCommand)] = () => new SignOutAdminCommand(Secret, Caller),
        [nameof(RedeemRecoveryCodeCommand)] = () => new RedeemRecoveryCodeCommand(Secret, Secret, Secret, Secret),
        [nameof(RedeemRecoveryResetCommand)] = () => new RedeemRecoveryResetCommand(Secret, Secret, Secret),
        [nameof(ContinueRecoveryEnrollmentCommand)] = () => new ContinueRecoveryEnrollmentCommand(Secret, Secret, Secret),
        [nameof(ConsumeBootstrapProofCommand)] = () => new ConsumeBootstrapProofCommand(Secret, Secret, Secret),
        [nameof(ResumeBootstrapEnrollmentCommand)] = () => new ResumeBootstrapEnrollmentCommand(Secret, Secret, Secret),
        [nameof(StartMfaEnrollmentCommand)] = () => new StartMfaEnrollmentCommand(Guid.NewGuid(), Secret),
        [nameof(CompleteMfaEnrollmentCommand)] = () => new CompleteMfaEnrollmentCommand(Guid.NewGuid(), Secret, Secret),
        [nameof(InviteAdminCommand)] = () => new InviteAdminCommand(Actor, Secret),
        [nameof(AcceptAdminInvitationCommand)] = () => new AcceptAdminInvitationCommand(Secret, Secret, Secret),
        [nameof(ReviewRecoveryResetCommand)] = () =>
            new ReviewRecoveryResetCommand(Caller, new AdminRecoveryReview(Secret, Secret, Secret, Secret, Confirmed: true)),
    };

    [Theory]
    [InlineData(nameof(SignInAdminCommand))]
    [InlineData(nameof(RefreshAdminSessionCommand))]
    [InlineData(nameof(SignOutAdminCommand))]
    [InlineData(nameof(RedeemRecoveryCodeCommand))]
    [InlineData(nameof(RedeemRecoveryResetCommand))]
    [InlineData(nameof(ContinueRecoveryEnrollmentCommand))]
    [InlineData(nameof(ReviewRecoveryResetCommand))]
    [InlineData(nameof(ConsumeBootstrapProofCommand))]
    [InlineData(nameof(ResumeBootstrapEnrollmentCommand))]
    [InlineData(nameof(StartMfaEnrollmentCommand))]
    [InlineData(nameof(CompleteMfaEnrollmentCommand))]
    [InlineData(nameof(InviteAdminCommand))]
    [InlineData(nameof(AcceptAdminInvitationCommand))]
    public void A_message_holding_a_secret_prints_only_its_type_name(string name)
    {
        var message = Messages[name]();

        var text = message.ToString();

        Assert.Equal(name, message.GetType().Name);
        Assert.Equal(name, text);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_listed_message_has_a_case()
    {
        var cases = typeof(IdentityMessageTextTests).GetMethod(nameof(A_message_holding_a_secret_prints_only_its_type_name))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        Assert.Equal(Messages.Keys.Order(StringComparer.Ordinal), cases.Order(StringComparer.Ordinal));
    }
}
