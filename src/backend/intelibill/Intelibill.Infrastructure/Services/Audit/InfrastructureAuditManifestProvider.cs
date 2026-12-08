using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Audit;

namespace Intelibill.Infrastructure.Services.Audit;

internal sealed class InfrastructureAuditManifestProvider : IAuditManifestProvider
{
    public void Configure(AuditManifestBuilder builder)
    {
        builder.NotAudited<AuditOutboxEntry>("Audit outbox queue; never audits itself.");
    }
}
