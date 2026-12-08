using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Audit;

namespace Intelibill.Infrastructure.Services.Audit;

internal sealed class IdentityAuditManifestProvider : IAuditManifestProvider
{
    public void Configure(AuditManifestBuilder builder)
    {
        builder.NotAudited<IdentityAuditOutboxEntry>("Global identity audit outbox queue; never audits itself.");
    }
}
