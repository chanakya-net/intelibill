using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Unit.Tests.Entities;

public class ServiceTests
{
    [Fact]
    public void Create_DefaultsSupplyClassToTaxable_AndUpdateChangesIt()
    {
        var service = Service.Create(
            Guid.NewGuid(),
            "SRV-001",
            "Basic Consulting",
            null,
            500m,
            "998311",
            18m,
            false,
            true,
            Guid.NewGuid());

        Assert.Equal(GstSupplyClass.Taxable, service.SupplyClass);

        service.Update(
            "Exempt Education",
            null,
            500m,
            "999293",
            0m,
            false,
            Guid.NewGuid(),
            GstSupplyClass.Exempt);

        Assert.Equal(GstSupplyClass.Exempt, service.SupplyClass);
    }
}
