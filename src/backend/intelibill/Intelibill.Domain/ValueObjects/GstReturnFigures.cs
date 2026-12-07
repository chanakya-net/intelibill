namespace Intelibill.Domain.ValueObjects;

/// <summary>
/// Canonical JSON representation of a GST return's figures and its lowercase hex SHA-256 hash.
/// Built by a return's figures source, never by <see cref="Entities.GstReturnPeriod"/>.
/// </summary>
public sealed record GstReturnFigures(string CanonicalJson, string Hash);
