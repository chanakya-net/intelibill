namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A shop affiliation decision delivery whose signed assertion was verified for its path and body digest.</summary>
public sealed record VerifiedAffiliationDelivery(Guid ReplayId, DateTimeOffset ExpiresAt, string Digest);
