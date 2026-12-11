using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed class PendingPaymentAttemptStore(LicensingDbContext db) : IPendingPaymentAttemptStore
{

    public async Task<PendingPaymentLease?> ClaimAsync(DateTimeOffset now, CancellationToken ct)
    {
        var token = Guid.NewGuid();
        var rows = await db.ClaimPendingPayment(now, token)
            .AsNoTracking()
            .Select(
                persistedRow => new Claimed((Guid)persistedRow.AccountId!, (Guid)persistedRow.AttemptId!))
            .ToListAsync(ct);
        return rows is [var row] ? new(row.AccountId, row.AttemptId, token) : null;
    }

    public Task<bool> LockAsync(
        PendingPaymentLease lease,
        DateTimeOffset now,
        CancellationToken ct) =>
        db.LockPendingPayment(lease.Token, now)
        .AsNoTracking()
        .Select(persistedRow => (bool)persistedRow.Value!)
        .SingleAsync(ct);

    public Task CompleteAsync(CancellationToken ct) => db.CompletePendingPayment()
        .SingleAsync(ct);

    public Task FinishAsync(
        PendingPaymentLease lease,
        DateTimeOffset now,
        bool terminal,
        CancellationToken ct) => db.FinishPendingPayment(lease.Token, now, terminal)
        .SingleAsync(ct);

    private sealed record Claimed(Guid AccountId, Guid AttemptId);
}
