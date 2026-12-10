namespace Intelibill.Tests.Observability;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ActivityCaptureTests
{
    public const string Name = "Licensing activity capture";
}
