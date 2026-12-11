using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Payments.Razorpay;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentProviderRoutingStore(LicensingDbContext db, IPaymentGatewayResolver gateways,
    TimeProvider clock, PaymentProviderConfiguration registry, PaymentProviderBindings bindings) : IPaymentProviderRoutingStore
{

    public async Task<ErrorOr<T>> InAuthorityAsync<T>(
        AdminSessionCaller caller,
        bool selection,
        Func<DateTimeOffset, CancellationToken, Task<ErrorOr<T>>> operation,
        CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            var actor = (await db.Set<AdminIdentity>()
                .Where(row => row.Id == caller.AdminId)
                .ForShare()
                .AsNoTracking()
                .ToListAsync(ct)).SingleOrDefault();
            var session = await AdminAuthorityLocks.LockSessionAsync(db, caller, ct);
            if (Authority(caller, actor, session, selection) is { } denied)
            {
                return denied;
            }

            await db.SetLocalConfigsAsync(
                    [
                    (LicensingSessionSetting.ProviderAdminId, caller.AdminId.ToString("D")),
                    (LicensingSessionSetting.ProviderSessionId, caller.SessionId.ToString("D"))],
                    ct);
            var result = await operation(session!.MfaVerifiedAt, ct);
            if (result.IsError)
            {
                return result;
            }

            if (Authority(caller, actor, session, selection) is { } expired)
            {
                return expired;
            }

            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ct.ThrowIfCancellationRequested();
            return Errors.Billing.PaymentStorageBusy;
        }
    }

    private Error? Authority(AdminSessionCaller caller, AdminIdentity? actor, AdminSession? session, bool selection)
    {
        var now = clock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now) ||
            actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        var grants = actor.Capabilities;
        if (selection ? !actor.IsPlatformOwner
            : (grants & (AdminCapability.PlatformOwner | AdminCapability.Billing | AdminCapability.Support)) == 0)
        {
            return Errors.PaymentProvider.Denied;
        }

        return selection && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now)
            ? Errors.PaymentProvider.RecentMfaRequired : null;
    }

    // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled connections.
    public Task ScopeOrderAsync(Guid account, Guid order, CancellationToken ct) => db.Database.ExecuteSqlAsync($"""
        SELECT set_config('app.billing_account_id', {account.ToString("D")}, true),
            set_config('app.manual_order_id', {order.ToString("D")}, true),
            set_config('app.manual_admin_id', current_setting('app.provider_admin_id', true), true),
            set_config('app.manual_session_id', current_setting('app.provider_session_id', true), true)
        """, ct);

    public async Task<PaymentProviderSelection> SelectedAsync(bool intention, CancellationToken ct)
    {
        if (!intention)
        {
            var read = await ReadAsync(false, ct);
            return read.Revision == 0 ? Bootstrap() : read;
        }

        var initialized = (await db.Set<PaymentProviderRoutingRecord>()
            .AsNoTracking()
            .Where(persistedRow => (persistedRow.Id == 1
                && persistedRow.Revision > 0))
            .ForShare()
            .Select(
                persistedRow => new RoutingRow((long)persistedRow.Revision, persistedRow.ProfileId, persistedRow.Pin))
            .ToListAsync(ct)).SingleOrDefault();
        if (initialized is not null)
        {
            return initialized.Selection();
        }

        var locked = await LockSelectionAsync(ct);
        if (locked.Revision != 0)
        {
            return locked;
        }

        var bootstrap = Bootstrap();
        if (bootstrap.Pin is null)
        {
            return locked;
        }

        await SaveBootstrapAsync(bootstrap, ct);
        return bootstrap with
        {
            Revision = 1
        };
    }

    private PaymentProviderSelection Bootstrap() => gateways.ForNewAttempts() is { } gateway
        ? new(0, gateway.Pin.ProviderId == RazorpayConfiguration.ProviderId
            ? PaymentProviderConfiguration.LegacyRazorpayProfileId : PaymentProviderConfiguration.LegacySimulatorProfileId,
            gateway.Pin) : new(
                0,
                null,
                null);

    public Task<PaymentProviderSelection> LockSelectionAsync(CancellationToken ct) => ReadAsync(true, ct);

    private async Task<PaymentProviderSelection> ReadAsync(bool locking, CancellationToken ct)
    {
        var query = locking ? db.Set<PaymentProviderRoutingRecord>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.Id == 1)
            .ForUpdate()
            .Select(
                persistedRow => new RoutingRow(
                    (long)persistedRow.Revision,
                    persistedRow.ProfileId,
                    persistedRow.Pin)) : db.Set<PaymentProviderRoutingRecord>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.Id == 1)
            .Select(
                persistedRow => new RoutingRow((long)persistedRow.Revision, persistedRow.ProfileId, persistedRow.Pin));
        var rows = await query
            .ToListAsync(ct);
        // An absent persisted selector is a configuration failure, never permission to resurrect legacy selection.
        return rows.SingleOrDefault()?.Selection() ?? new(-1, null, null);
    }

    private async Task SaveBootstrapAsync(PaymentProviderSelection bootstrap, CancellationToken ct)
    {
        foreach (var profile in registry.Profiles
            .Where(p => gateways.ForPin(p.Pin) is not null))
        {
            await bindings.RetainAsync(profile, ct, bootstrap: true);
        }

        var pin = JsonSerializer.Serialize(bootstrap.Pin);
        {
            var statementRow = CreatePaymentProviderSelectionRecordForSaveBootstrap(bootstrap, pin, clock);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            await statementWrite.SaveChangesAsync(ct);
        }

        await AdvanceRoutingAsync(0, 1, bootstrap.ProfileId, pin, ct);
    }

    /// <summary>
    /// Moves the locked selector exactly one revision forward to the selection audited just before it in this
    /// transaction. The row was locked and read at <paramref name = "from"/>, so any other count is a broken invariant.
    /// </summary>
    private async Task AdvanceRoutingAsync(long from, long to, string? profileId, string pin, CancellationToken ct)
    {
        if (to != from + 1)
        {
            throw new InvalidOperationException("A provider selection must advance the routing revision by one.");
        }

        var updated = await db.Set<PaymentProviderRoutingRecord>()
            .Where(persistedRow => (persistedRow.Id == 1
                && persistedRow.Revision == from))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.Revision, to)
            .SetProperty(persistedRow => persistedRow.ProfileId, profileId)
            .SetProperty(persistedRow => persistedRow.Pin, pin),
                ct);
        if (updated != 1)
        {
            throw new InvalidOperationException("The locked provider selector was not at the expected revision.");
        }
    }

    public async Task<StoredProviderSelection?> OperationAsync(Guid key, CancellationToken ct)
    {
        var row = await db.Set<PaymentProviderSelectionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.OperationKey != null
                && persistedRow.OperationKey == key))
            .Select(
                persistedRow => new OperationRow(persistedRow.RequestHash!, persistedRow.Receipt!))
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(
                row.RequestHash,
                JsonSerializer.Deserialize<PaymentProviderSelectionReceipt>(row.Receipt)!);
    }

    public async Task<bool> SaveAsync(PaymentProviderSelection previous, string hash, string reason,
        PaymentProviderSelectionReceipt receipt, CancellationToken ct)
    {
        var profile = registry.Profiles.SingleOrDefault(p => p.Id == receipt.ProfileId && p.Pin == receipt.Pin);
        if (profile is not null && !await bindings.RetainAsync(profile, ct))
        {
            return false;
        }

        foreach (var retained in registry.Profiles.Where(p => p.Id != receipt.ProfileId && gateways.ForPin(p.Pin) is not null))
        {
            await bindings.RetainAsync(retained, ct);
        }

        var pin = JsonSerializer.Serialize(receipt.Pin);
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.payment_provider_selections (revision, profile_id, pin, previous_pin, provenance, admin_id,
                session_id, mfa_verified_at, operation_key, request_hash, reason, selected_at, receipt)
            VALUES ({receipt.Revision}, {receipt.ProfileId}, {pin}::jsonb, {JsonSerializer.Serialize(previous.Pin)}::jsonb,
                'PlatformOwner', {receipt.AdminId}, nullif(current_setting('app.provider_session_id', true), '')::uuid,
                {receipt.MfaVerifiedAt}, {receipt.OperationKey}, {hash}, {reason}, {receipt.SelectedAt},
                {JsonSerializer.Serialize(receipt)}::jsonb)
            """, ct);
        await AdvanceRoutingAsync(previous.Revision, receipt.Revision, receipt.ProfileId, pin, ct);
        return true;
    }

    private sealed record RoutingRow(long Revision, string? ProfileId, string? Pin)
    {
        internal PaymentProviderSelection Selection() => new(Revision, ProfileId,
            Pin is null ? null : JsonSerializer.Deserialize<PaymentProviderPin>(Pin));
    }
    private sealed record OperationRow(string RequestHash, string Receipt);
}
