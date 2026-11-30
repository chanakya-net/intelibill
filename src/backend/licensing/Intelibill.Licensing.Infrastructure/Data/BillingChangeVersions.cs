using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>Coalesces notifications by account in the owning transaction. Flushes after business locks and before commit.</summary>
internal sealed class BillingChangeVersions : DbTransactionInterceptor
{
    internal static BillingChangeVersions Instance { get; } = new();
    private readonly ConditionalWeakTable<DbTransaction, PendingChanges> pending = new();

    internal static Task AccountAsync(LicensingDbContext db, Guid account, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Mark(db, account, shared: true);
        return Task.CompletedTask;
    }

    internal static Task ActorAsync(LicensingDbContext db, Guid actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Changes(db).Actors.Add(actor);
        return Task.CompletedTask;
    }

    internal static async Task OrderAsync(LicensingDbContext db, Guid account, Guid order, CancellationToken ct)
    {
        var shared = await db.Database.SqlQuery<bool>($"""
            SELECT NOT (snapshot ? 'increase' OR snapshot ? 'reduction') AS "Value" FROM public.checkout_orders
            WHERE account_id={account} AND order_id={order}
            """).SingleOrDefaultAsync(ct);
        Mark(db, account, shared);
    }

    private static void Mark(LicensingDbContext db, Guid account, bool shared)
    {
        var changes = Changes(db);
        changes.Accounts[account] = shared || changes.Accounts.GetValueOrDefault(account);
    }

    private static PendingChanges Changes(LicensingDbContext db)
    {
        var active = db.Database.CurrentTransaction ?? throw new InvalidOperationException("A billing change needs a transaction.");
        var changes = Instance.pending.GetOrCreateValue(active.GetDbTransaction());
        if (changes.TransactionId != active.TransactionId)
        {
            changes.Accounts.Clear();
            changes.Actors.Clear();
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

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        using var command = Command(transaction, eventData.TransactionId);
        command?.ExecuteNonQuery();
        return result;
    }

    private NpgsqlCommand? Command(DbTransaction transaction, Guid transactionId)
    {
        if (!pending.TryGetValue(transaction, out var changes)) return null;
        pending.Remove(transaction);
        if (changes.TransactionId != transactionId) return null;
        var accounts = changes.Accounts;
        var tx = (NpgsqlTransaction)transaction;
        var command = new NpgsqlCommand("""
            SELECT set_config('app.billing_change_writer','on',true);
            UPDATE public.billing_finance_cursor SET revision=revision+1 WHERE singleton AND cardinality(@accounts)>0;
            INSERT INTO public.billing_change_versions(account_id,revision,account_stamp,owner_stamp)
            SELECT account,1,CASE WHEN shared THEN gen_random_uuid() ELSE '00000000-0000-0000-0000-000000000000'::uuid END,gen_random_uuid()
            FROM unnest(@accounts,@shared) changed(account,shared) ORDER BY account
            ON CONFLICT(account_id) DO UPDATE SET revision=billing_change_versions.revision+1,
              account_stamp=CASE WHEN excluded.account_stamp='00000000-0000-0000-0000-000000000000'::uuid
                THEN billing_change_versions.account_stamp ELSE excluded.account_stamp END,
              owner_stamp=excluded.owner_stamp;
            INSERT INTO public.billing_actor_change_versions(actor_id,stamp)
            SELECT actor,gen_random_uuid() FROM unnest(@actors) actor ORDER BY actor
            ON CONFLICT(actor_id) DO UPDATE SET stamp=excluded.stamp;
            """, tx.Connection, tx);
        command.Parameters.AddWithValue("accounts", accounts.Keys.ToArray());
        command.Parameters.AddWithValue("actors", changes.Actors.ToArray());
        command.Parameters.AddWithValue("shared", accounts.Values.ToArray());
        return command;
    }

    private sealed class PendingChanges
    {
        public Guid TransactionId { get; set; }
        public HashSet<Guid> Actors { get; } = [];
        public Dictionary<Guid, bool> Accounts { get; } = [];
    }
}
