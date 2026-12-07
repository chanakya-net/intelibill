using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Tests.Fixtures;

internal static class TestSupplierProfiles
{
    public static SupplierGstProfile Karnataka { get; } =
        SupplierGstProfile.Create(SupplierRegistrationType.Unregistered, null, "29", null, null).Value;
}
