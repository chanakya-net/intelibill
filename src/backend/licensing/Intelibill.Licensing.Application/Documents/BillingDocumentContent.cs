namespace Intelibill.Licensing.Application.Documents;

public sealed record BillingDocumentContent(Guid VersionId, string Sha256, byte[] Bytes)
{
    public override string ToString() => "[REDACTED]";
}
