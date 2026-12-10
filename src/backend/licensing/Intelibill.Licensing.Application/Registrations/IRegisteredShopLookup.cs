using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Registrations;

/// <summary>Searches registered shops for a provider session whose live grant includes registration read.</summary>
public interface IRegisteredShopLookup
{
    Task<ErrorOr<RegisteredShopPage>> ReadAsync(AdminSessionCaller caller, RegisteredShopRequest? request, CancellationToken ct);
}
