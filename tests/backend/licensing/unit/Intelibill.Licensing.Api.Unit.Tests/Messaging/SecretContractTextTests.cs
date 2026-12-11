using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Restrictions;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

public sealed class SecretContractTextTests
{
    private const string Secret = "contract-text-secret-canary";

    private static readonly Dictionary<string, Func<object>> Payloads = new(StringComparer.Ordinal)
    {
        [nameof(AdminSessionGrant)] = () => new AdminSessionGrant(null!, Secret, DateTimeOffset.UnixEpoch),
        [nameof(IssuedRecoveryReset)] = () => new IssuedRecoveryReset(Guid.NewGuid(), Secret, DateTimeOffset.UnixEpoch),
        [nameof(SuspendAccessCommand)] = () => CanaryBodies.Create<SuspendAccessCommand>(Secret),
        [nameof(ReleaseSuspensionCommand)] = () => CanaryBodies.Create<ReleaseSuspensionCommand>(Secret),
        [nameof(ReviewReopeningCommand)] = () => CanaryBodies.Create<ReviewReopeningCommand>(Secret),
        [nameof(ReviewPaymentCommand)] = () => CanaryBodies.Create<ReviewPaymentCommand>(Secret),
    };

    public static TheoryData<string> Cases => [with(Payloads.Keys)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Secret_results_and_inner_request_bodies_print_only_their_type(string name)
    {
        var payload = Payloads[name]();

        Assert.Equal(name, payload.ToString());
    }
}
