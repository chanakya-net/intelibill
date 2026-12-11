using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Reporting;

internal sealed class BillingLookupReader(LicensingDbContext db) : IBillingLookupReader
{

    public Task<long> FinanceRevisionAsync(
        AdminSessionCaller caller,
        CancellationToken ct) =>
        db.BillingFinanceChangeRevision(caller.AdminId, caller.SessionId)
        .AsNoTracking()
        .Select(persistedRow => (long)persistedRow.Value!)
        .SingleAsync(ct);

    public Task<List<BillingDescriptor>> DescriptorsAsync(AdminSessionCaller caller, BillingDescriptorRequest request,
        DateTimeOffset at, CancellationToken ct)
    {
        var targets = request.Targets.Distinct().ToArray();
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        return db.Database.SqlQuery<BillingDescriptor>($"""
            SELECT a.id AS account_id, a.name AS account_name, a.reference AS account_reference,
                o.id AS order_id, o.name AS order_name, o.reference AS order_reference
            FROM unnest({targets.Select(t => t.AccountId).ToArray()}, {targets.Select(t => t.OrderId).ToArray()}) t(account_id,order_id)
            CROSS JOIN LATERAL public.provider_billing_lookup({caller.AdminId},{caller.SessionId},'accounts',NULL,
                {request.Purpose},t.account_id::text,NULL,NULL,NULL,NULL,NULL,NULL,{at}) a
            LEFT JOIN LATERAL public.provider_billing_lookup({caller.AdminId},{caller.SessionId},'order-descriptor',t.account_id,
                {request.Purpose},t.order_id::text,NULL,NULL,NULL,NULL,NULL,NULL,{at}) o ON t.order_id=o.id
            WHERE a.id=t.account_id
            """).ToListAsync(ct);
    }

    public Task<List<BillingLookupItemV1>> PageAsync(BillingLookupScope scope, BillingLookupRequestV1 request,
        ReportingCursor? after, DateTimeOffset at, CancellationToken ct)
    {
        FormattableString sql = scope.Provider ? (FormattableString)$"""
            SELECT * FROM public.provider_billing_lookup({scope.Actor},{scope.Session},{scope.Kind},{scope.Account}::uuid,
                {scope.Purpose},{request.Query},{after?.LastKey}::text,{after?.LastAt}::timestamptz,{after?.LastShop}::uuid,
                {request.AmountPaise}::bigint,{request.BillingDate}::date,{request.State}::text,{at})
            """ : $"""
            SELECT * FROM public.billing_lookup_orders({scope.Account},{scope.Actor},{scope.Purpose},{request.Query},
                {after?.LastAt}::timestamptz,{after?.LastShop}::uuid,{request.AmountPaise}::bigint,
                {request.BillingDate}::date,{request.State}::text,{at})
            """;
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        return db.Database.SqlQuery<BillingLookupItemV1>(sql).ToListAsync(ct);
    }
}
