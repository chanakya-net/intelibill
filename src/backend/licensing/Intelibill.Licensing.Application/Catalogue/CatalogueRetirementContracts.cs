
namespace Intelibill.Licensing.Application.Catalogue;

public sealed record RetirePlanVersion(Guid OperationKey, int ExpectedVersion, string? Reason, bool Confirmed);
public sealed record PlanRetirementView(Guid OperationKey, Guid PlanId, Guid VersionId, int ExpectedVersion,
    string Reason, DateTimeOffset RetiredAt);
public sealed record PlanRetirementSummary(string Reason, DateTimeOffset RetiredAt);
