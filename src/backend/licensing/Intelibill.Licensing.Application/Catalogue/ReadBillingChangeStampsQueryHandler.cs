using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Reads the change stamps through the reader, which checks the delegation itself.</summary>
public sealed class ReadBillingChangeStampsQueryHandler(IBillingChangeStampReader reader)
{
    public Task<ErrorOr<BillingChangeStampsV1>> Handle(ReadBillingChangeStampsQuery message, CancellationToken ct) =>
        reader.ReadAsync(message.Proof, ct);
}
