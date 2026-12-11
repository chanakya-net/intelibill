using Microsoft.Extensions.DependencyInjection;
using Xunit.v3;


namespace Intelibill.Integration.Tests;

/// <summary>Real merchant API and database with a throwaway offline signing key for the browser fixture.</summary>
public sealed class OfflineReceiptBrowserHost() : OfflinePermitHttpFixture(new PostgreSqlTestFixture(), new TestOutputHelper())
{
    public ApiWebApplicationFactory CreateFactory() =>
        CreateHost(configure: services => services.AddSingleton(TimeProvider.System));

    public string KeyId => _keyA.Id;

    public string PublicKey => Convert.ToBase64String(_keyA.PublicKey);

    public async Task EnableOfflineAuthorityAsync(Guid shopId)
    {
        _clock.Now = TimeProvider.System.GetUtcNow();
        var binding = await BindAsync(shopId);
        await ApplyAsync(binding, _clock.Now.AddDays(4));
        await EnforceAsync(shopId);
    }
}
