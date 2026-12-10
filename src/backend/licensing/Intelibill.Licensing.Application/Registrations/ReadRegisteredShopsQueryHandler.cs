using ErrorOr;

namespace Intelibill.Licensing.Application.Registrations;

public sealed class ReadRegisteredShopsQueryHandler(IRegisteredShopLookup directory)
{
    public Task<ErrorOr<RegisteredShopPage>> Handle(ReadRegisteredShopsQuery message, CancellationToken ct)
    {
        var (caller, request) = message;
        return directory.ReadAsync(caller, request, ct);
    }
}
