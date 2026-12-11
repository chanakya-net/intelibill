using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Reads the change stamps through the reader, which checks the delegation itself.</summary>
public sealed class ReadBillingChangeStampsQueryHandler(IBillingChangeStampReader reader)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<BillingChangeStampsV1>> Handle(ReadBillingChangeStampsQuery message, CancellationToken ct) =>
        reader.ReadAsync(message.Proof, ct);
#pragma warning restore CA1062
}
