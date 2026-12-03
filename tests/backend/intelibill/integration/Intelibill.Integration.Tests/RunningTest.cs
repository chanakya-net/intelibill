namespace Intelibill.Integration.Tests;

/// <summary>
/// Names the test a class instance was built for. xUnit builds one instance per test, so a host
/// declared as a field can still be shaped for a single test of the class.
/// </summary>
internal static class RunningTest
{
    public static bool Is(string methodName) => TestContext.Current.TestMethod?.MethodName == methodName;
}
