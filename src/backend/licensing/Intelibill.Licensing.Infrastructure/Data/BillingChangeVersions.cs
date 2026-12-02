using System.Data.Common;
using System.Runtime.CompilerServices;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>
/// Coalesces notifications by account in the owning transaction. Flushes after business locks and before commit.
/// The same flush marks each changed account as due for reminder planning. Once the transaction has committed,
/// the changed scopes go to <see cref="IBillingChangeHintPublisher"/> so open merchant billing pages can refresh.
/// </summary>
internal sealed class BillingChangeVersions : DbTransactionInterceptor
{
    private const int ActorOnly = 0;
    private const int OwnerOnly = 1;
    private const int Shared = 2;

    internal static BillingChangeVersions Instance { get; } = new();
    private readonly ConditionalWeakTable<DbTransaction, PendingChanges> pending = new();
    private readonly ConditionalWeakTable<DbTransaction, BillingChangeHintV1> flushed = new();

    internal static Task AccountAsync(LicensingDbContext db, Guid account, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Mark(db, account, Shared);
        return Task.CompletedTask;
    }

    internal static Task ActorAsync(LicensingDbContext db, Guid actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Changes(db).Actors.Add(actor);
        return Task.CompletedTask;
    }

    /// <summary>The caller has written the public catalogue stamp in this transaction.</summary>
    internal static void CatalogueChanged(LicensingDbContext db) => Changes(db).Catalogue = true;

    internal static async Task OrderAsync(LicensingDbContext db, Guid account, Guid order, CancellationToken ct)
    {
        var orderAudience = await db.Database.SqlQuery<OrderAudience>($"""
            SELECT CASE WHEN snapshot ? 'increase' THEN {ActorOnly}
                        WHEN snapshot ? 'reduction' THEN {OwnerOnly} ELSE {Shared} END AS audience, actor_id
            FROM public.checkout_orders WHERE account_id={account} AND order_id={order}
            """).SingleOrDefaultAsync(ct);
        Mark(db, account, orderAudience?.Audience ?? ActorOnly);
        if (orderAudience is { Audience: ActorOnly }) Changes(db).PrivateOrders.Add((account, orderAudience.ActorId));
    }

    private static void Mark(LicensingDbContext db, Guid account, int audience)
    {
        var changes = Changes(db);
        changes.Accounts[account] = Math.Max(audience, changes.Accounts.GetValueOrDefault(account));
    }

    private static PendingChanges Changes(LicensingDbContext db)
    {
        var active = db.Database.CurrentTransaction ?? throw new InvalidOperationException("A billing change needs a transaction.");
        var changes = Instance.pending.GetOrCreateValue(active.GetDbTransaction());
        if (changes.TransactionId != active.TransactionId)
        {
            changes.Accounts.Clear();
            changes.Actors.Clear();
            changes.PrivateOrders.Clear();
            changes.Catalogue = false;
            changes.TransactionId = active.TransactionId;
        }
        return changes;
    }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
        TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (Command(transaction, eventData.TransactionId) is { } command)
        {
            await using (command)
                await command.ExecuteNonQueryAsync(cancellationToken);
        }
        return result;
    }

    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result)
    {
        using var command = Command(transaction, eventData.TransactionId);
        command?.ExecuteNonQuery();
        return result;
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        PublishHint(transaction, eventData.Context);
        return Task.CompletedTask;
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        PublishHint(transaction, eventData.Context);

    private void PublishHint(DbTransaction transaction, DbContext? context)
    {
        if (!flushed.TryGetValue(transaction, out var hint))
            return;

        flushed.Remove(transaction);
        context?.GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()
            ?.ApplicationServiceProvider
            ?.GetService<IBillingChangeHintPublisher>()
            ?.Publish(hint);
    }

    private NpgsqlCommand? Command(DbTransaction transaction, Guid transactionId)
    {
        if (!pending.TryGetValue(transaction, out var changes)) return null;
        pending.Remove(transaction);
        if (changes.TransactionId != transactionId) return null;
        var accounts = changes.Accounts;
        flushed.AddOrUpdate(transaction, new BillingChangeHintV1([.. accounts.Keys], [.. changes.Actors], changes.Catalogue));
        // A catalogue-only change wrote its own stamp and has no account or actor rows to flush.
        if (accounts.Count == 0 && changes.Actors.Count == 0 && changes.PrivateOrders.Count == 0)
            return null;

        var tx = (NpgsqlTransaction)transaction;
        var command = new NpgsqlCommand("""
            SELECT set_config('app.billing_change_writer','on',true),
                set_config('app.billing_changed_accounts',array_to_string(@accounts,','),true),
                set_config('app.billing_changed_actors',array_to_string(@actors,','),true),
                set_config('app.billing_changed_order_creators',array_to_string(ARRAY(
                    SELECT account::text || '/' || actor::text FROM unnest(@privateAccounts,@privateActors) item(account,actor)),','),true);
            UPDATE public.billing_finance_cursor SET revision=DEFAULT WHERE cardinality(@accounts)>0;
            INSERT INTO public.billing_change_versions(account_id,owner_only,stamp)
            SELECT account,owner_only,gen_random_uuid() FROM unnest(@accounts,@audiences) changed(account,audience)
            CROSS JOIN (VALUES (false,2),(true,1)) scope(owner_only,minimum)
            WHERE audience>=minimum ORDER BY account,owner_only
            ON CONFLICT(account_id,owner_only) DO UPDATE SET stamp=excluded.stamp;
            INSERT INTO public.billing_order_actor_stamps(account_id,actor_id,stamp)
            SELECT account,actor,gen_random_uuid() FROM unnest(@privateAccounts,@privateActors) item(account,actor) ORDER BY account,actor
            ON CONFLICT(account_id,actor_id) DO UPDATE SET stamp=excluded.stamp;
            INSERT INTO public.billing_actor_change_versions(actor_id,stamp)
            SELECT actor,gen_random_uuid() FROM unnest(@actors) actor ORDER BY actor
            ON CONFLICT(actor_id) DO UPDATE SET stamp=excluded.stamp;
            INSERT INTO public.notification_planning_schedule AS s(account_id,change_pending)
            SELECT account,true FROM unnest(@accounts) account ORDER BY account
            ON CONFLICT(account_id) DO UPDATE SET change_pending=true,revision=s.revision+1;
            """, tx.Connection, tx);
        command.Parameters.AddWithValue("accounts", accounts.Keys.ToArray());
        command.Parameters.AddWithValue("actors", changes.Actors.ToArray());
        command.Parameters.AddWithValue("audiences", accounts.Values.ToArray());
        command.Parameters.AddWithValue("privateAccounts", changes.PrivateOrders.Select(item => item.Account).ToArray());
        command.Parameters.AddWithValue("privateActors", changes.PrivateOrders.Select(item => item.Actor).ToArray());
        return command;
    }

    private sealed record OrderAudience(int Audience, Guid ActorId);

    private sealed class PendingChanges
    {
        public Guid TransactionId { get; set; }
        public HashSet<Guid> Actors { get; } = [];
        public HashSet<(Guid Account, Guid Actor)> PrivateOrders { get; } = [];
        public Dictionary<Guid, int> Accounts { get; } = [];
        public bool Catalogue { get; set; }
    }
}
