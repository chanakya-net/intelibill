using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>Receives the scopes of a billing change after its transaction committed. Must not block or throw.</summary>
public interface IBillingChangeHintPublisher
{
    void Publish(BillingChangeHintV1 hint);
}
