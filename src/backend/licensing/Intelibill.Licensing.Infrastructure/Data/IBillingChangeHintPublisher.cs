using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>Passes committed billing change scopes to the merchant replicas connected to this Licensing replica.</summary>
public interface IBillingChangeHintPublisher
{
    /// <summary>False while no merchant is connected, so this replica need not listen for changes.</summary>
    bool HasListeners { get; }

    /// <summary>Must not block or throw.</summary>
    void Publish(BillingChangeHintV1 hint);
}
