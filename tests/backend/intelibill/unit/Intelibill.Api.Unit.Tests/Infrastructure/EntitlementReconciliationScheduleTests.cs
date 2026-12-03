using Intelibill.Shared.Security;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

public sealed class EntitlementReconciliationScheduleTests
{
    private static readonly DateTimeOffset QueuedAt = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 900)]
    [InlineData(5, 990)]
    [InlineData(6, 900)]
    [InlineData(255, 954)]
    public void DefaultScheduleFallsFifteenToSixteenAndAHalfMinutesLaterSpreadByShop(byte firstByte, int expectedSeconds)
    {
        var next = new EntitlementTransportOptions().NextReconciliationAt(Shop(firstByte), QueuedAt);

        Assert.Equal(QueuedAt.AddSeconds(expectedSeconds), next);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(5, 55)]
    public void AConfiguredIntervalKeepsTheSameProportionalSpread(byte firstByte, int expectedSeconds)
    {
        var options = new EntitlementTransportOptions { ReconciliationSeconds = 50 };

        Assert.Equal(QueuedAt.AddSeconds(expectedSeconds), options.NextReconciliationAt(Shop(firstByte), QueuedAt));
    }

    [Theory]
    [InlineData(1, 50)]
    [InlineData(1_000_000, 86_400)]
    public void TheIntervalStaysBetweenFiftySecondsAndOneDay(int configuredSeconds, int expectedSeconds)
    {
        var options = new EntitlementTransportOptions { ReconciliationSeconds = configuredSeconds };

        Assert.Equal(QueuedAt.AddSeconds(expectedSeconds), options.NextReconciliationAt(Shop(0), QueuedAt));
    }

    private static Guid Shop(byte firstByte)
    {
        var bytes = new byte[16];
        bytes[0] = firstByte;
        return new Guid(bytes);
    }
}
