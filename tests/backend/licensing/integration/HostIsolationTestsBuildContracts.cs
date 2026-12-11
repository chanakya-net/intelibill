
namespace Intelibill.Licensing.Integration.Tests;

public sealed class HostIsolationTestsBuildContracts(ITestOutputHelper output)
{
    [Fact]
    public void SolutionsAndProductionReferences_PreserveBoundaries()
    {
        ProjectBoundaryAssertions.Verify();
        output.WriteLine(
            "Licensing production closure stays within licensing/shared code. Both solution memberships and " +
            "central package ownership verified.");
    }
}
