using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Reporting;

namespace Intelibill.Licensing.Api.Realtime;

internal sealed class FinanceUpdatesHub(AdminSignInHttp http, IServiceScopeFactory scopes) : AdminLiveHub(http, scopes)
{
    protected override Task<ErrorOr<long>> ReadRevisionAsync(IServiceProvider services, AdminSessionCaller caller, CancellationToken ct) =>
        services.GetRequiredService<FinanceRevisionOperation>().FinanceRevisionAsync(caller, ct);
}
