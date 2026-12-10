using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class ResponseObserverTests
{
    private static readonly string[] BeforeSecond = ["fault hook", "first"];
    private static readonly string[] Completed = ["fault hook", "first", "second"];

    [Fact]
    public async Task Every_observer_finishes_before_the_response_is_returned()
    {
        using var transport = new EntitlementDeliveryTransport();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://merchant.test/observed");
        using var response = new HttpResponseMessage(HttpStatusCode.NoContent);
        var steps = new List<string>();
        transport.AfterCommit = (_, _, _) =>
        {
            steps.Add("fault hook");
            return Task.CompletedTask;
        };
        transport.ResponseObserved += async (_, _, _) =>
        {
            await Task.Yield();
            steps.Add("first");
        };
        transport.ResponseObserved += (_, _, _) =>
        {
            Assert.Equal(BeforeSecond, steps);
            steps.Add("second");
            return Task.CompletedTask;
        };

        await transport.ObserveResponseAsync(request, response, CancellationToken.None);

        Assert.Equal(Completed, steps);
    }

    [Fact]
    public async Task Disposing_one_recorder_leaves_other_recorders_and_the_fault_hook_registered()
    {
        using var transport = new EntitlementDeliveryTransport();
        using var merchant = new MerchantReceiverAnswers(transport);
        using var signed = new SignedReceiverAnswers(transport);
        using var delegated = new DelegatedCalls(transport);
        var calls = 0;
        transport.AfterCommit = (_, _, _) =>
        {
            calls++;
            return Task.CompletedTask;
        };
        merchant.Dispose();
        signed.Dispose();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://licensing.test/internal/licensing/v1/customer/accounts");
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };

        await transport.ObserveResponseAsync(request, response, CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Single(delegated.Take());
    }
}
