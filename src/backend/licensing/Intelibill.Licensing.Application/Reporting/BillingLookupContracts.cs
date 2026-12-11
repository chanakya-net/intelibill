using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

public sealed record BillingDescriptorTarget(Guid AccountId, Guid? OrderId);
public sealed record BillingDescriptorRequest(string Purpose, BillingDescriptorTarget[] Targets);
public sealed record BillingDescriptor(Guid AccountId, string AccountName, string AccountReference, Guid? OrderId,
    string? OrderName, string? OrderReference);
public sealed record BillingDescriptorPage(List<BillingDescriptor> Items);

public interface IBillingLookupReader
{
    Task<long> FinanceRevisionAsync(AdminSessionCaller caller, CancellationToken ct);
    Task<List<BillingDescriptor>> DescriptorsAsync(AdminSessionCaller caller, BillingDescriptorRequest request, DateTimeOffset at,
        CancellationToken ct);
    Task<List<BillingLookupItemV1>> PageAsync(
        BillingLookupScope scope, BillingLookupRequestV1 request, ReportingCursor? after, DateTimeOffset at, CancellationToken ct);
}

public sealed record BillingLookupScope(string Kind, string Purpose, Guid? Account, Guid Actor, Guid Session, bool Provider, int LiveRole);

public sealed record BillingLookupClock(TimeProvider Time);
