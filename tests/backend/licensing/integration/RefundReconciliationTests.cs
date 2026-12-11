using System.Net;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RefundReconciliationTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task ApprovalCreatesExactlyOneDiscoverableOnlineAttempt()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        await RefundRequestTests.DrainAsync(fixture);
        var snapshots = await fixture.CountAsync("entitlement_snapshots");
        var at = Instant.AddDays(10);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var preview = await PreviewAsync(billing, package.Account, request, 4500, "EndAt", at);
        var command = Command(preview, 4500, "EndAt", at);
        var receipt = await ReadAsync(await ApproveAsync(billing, package.Account, request, command), HttpStatusCode.Created);
        Assert.Equal(snapshots, await fixture.CountAsync("entitlement_snapshots"));
        var term = (await AccessStatusFixture.ReadAsync(await AccessStatusFixture.ShopStatusAsync(
            package.Shops[0].Client, package.Shops[0].ShopId))).GetProperty("term");
        Assert.Equal(preview.GetProperty("access").GetProperty("previousPaidThrough").GetDateTimeOffset(),
            term.GetProperty("paidThrough").GetDateTimeOffset());
        var replay = await ReadAsync(await ApproveAsync(billing, package.Account, request, command), HttpStatusCode.OK);
        Assert.Equal(receipt.GetProperty("reservationId").GetGuid(), replay.GetProperty("reservationId").GetGuid());
        Assert.Equal(1L, await fixture.CountAsync("refund_attempts", "amount_paise = 4500"));
    }

    [Fact]
    public async Task OnlineApprovalQueuesItsOwnAttemptAndWorkOnce()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        await RefundRequestTests.DrainAsync(fixture);
        var at = Instant.AddDays(10);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var command = Command(await PreviewAsync(billing, package.Account, request, 4500, "EndAt", at), 4500, "EndAt", at);
        var receipt = await ReadAsync(await ApproveAsync(billing, package.Account, request, command), HttpStatusCode.Created);
        await ReadAsync(await ApproveAsync(billing, package.Account, request, command), HttpStatusCode.OK);
        var reservation = receipt.GetProperty("reservationId").GetGuid();
        var decision = receipt.GetProperty("accessDecisionId").GetGuid();

        // One attempt, copied from its approval, bound to the original provider order and payment and to the shops.
        Assert.Equal(1L, await fixture.CountAsync("refund_attempts"));
        Assert.Equal(1L, await fixture.CountAsync("refund_attempts r", $"""
            r.reservation_id = '{reservation:D}' AND r.decision_id = '{decision:D}'
                AND r.predecessor IS NULL AND r.capacity_revision = 0 AND r.affiliations ? '{package.Shops[0].ShopId:D}'
                AND EXISTS (SELECT FROM public.refund_approvals a
                    JOIN public.refund_access_decisions d USING (account_id, approval_id)
                    JOIN public.verified_payments v USING (account_id, order_id, attempt_id)
                    JOIN public.payment_attempt_sessions s USING (account_id, attempt_id)
                    WHERE a.reservation_id = r.reservation_id AND a.approval_id = r.approval_id
                        AND d.decision_id = r.decision_id AND a.amount_paise = 4500
                        AND (a.account_id, a.refund_request_id, a.confirmation_id, a.order_id, a.attempt_id,
                            a.provider_id, a.provider_account_id, a.environment, a.configuration_version,
                            a.amount_paise, a.currency, a.payment_amount_paise)
                            = (r.account_id, r.refund_request_id, r.confirmation_id, r.order_id, r.attempt_id,
                                r.provider_id, r.provider_account_id, r.environment, r.configuration_version,
                                r.amount_paise, r.currency, r.payment_amount_paise)
                        AND r.order_reference = s.provider_order_reference
                        AND r.payment_reference = v.provider_payment_reference
                        AND r.affiliations = (SELECT jsonb_object_agg(x.shop_id, x.request_id)
                            FROM public.refund_target_shops(d.account_id, d.term_id, d.decided_at) x))
            """));
        // One fresh work row, due when the approval was decided, so the refund worker sends it.
        Assert.Equal(1L, await fixture.CountAsync("refund_work"));
        Assert.Equal(1L, await fixture.CountAsync("refund_work w", $"""
            w.reservation_id = '{reservation:D}' AND w.state = 'Reserved' AND w.token IS NULL AND w.lease_until IS NULL
                AND w.checks = 0 AND NOT w.wake_pending AND w.refund_reference IS NULL
                AND w.due_at = (SELECT a.decided_at FROM public.refund_approvals a WHERE a.reservation_id = w.reservation_id)
            """));
        Assert.Equal(0L, await fixture.CountAsync("refund_applications"));
        await AssertRuntimeCannotQueueForeignRefundWorkAsync(fixture, package.Account, reservation, decision);
    }

    /// <summary>
    /// Even inside a live provider refund scope, the runtime role may queue only work for an approval and decision
    /// its own transaction created.
    /// </summary>
    private static async Task AssertRuntimeCannotQueueForeignRefundWorkAsync(SubscriptionRenewalFixture fixture, Guid account,
        Guid reservation, Guid decision)
    {
        var scope = $"FROM public.refund_approvals WHERE reservation_id = '{reservation:D}'";
        var admin = (Guid)(await fixture.ScalarAsync($"SELECT admin_id {scope}"))!;
        var session = (Guid)(await fixture.ScalarAsync($"SELECT session_id {scope}"))!;
        var decided = (DateTime)(await fixture.ScalarAsync($"SELECT decided_at {scope}"))!;
        foreach (var statement in new[]
        {
            "INSERT INTO public.refund_attempts SELECT * FROM public.refund_attempts WHERE reservation_id = @reservation",
            "INSERT INTO public.refund_work (reservation_id, due_at) VALUES (@reservation, @decided)",
            """
            INSERT INTO public.refund_applications (account_id, decision_id, disposition, observed_at)
            VALUES (@account::uuid, @decision, 'Applied', @decided)
            """,
        })
        {
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
            await using var connection = new NpgsqlConnection(fixture.Hosts.Database.Login(
                fixture.Hosts.Fixture.Owner.Database!, "licensing_runtime").ConnectionString);
#pragma warning restore CA2000
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var parameters = new (string, object)[] { ("account", account.ToString("D")), ("admin", admin.ToString("D")),
                ("session", session.ToString("D")), ("reservation", reservation), ("decision", decision),
                ("decided", DateTime.SpecifyKind(decided, DateTimeKind.Utc)) };
            NpgsqlCommand Sql(string sql)
            {
                var command = new NpgsqlCommand(sql, connection, transaction);
                foreach (var (name, value) in parameters)
                {
                    if (sql.Contains('@' + name, StringComparison.Ordinal))
                    {
                        command.Parameters.AddWithValue(name, value);
                    }
                }

                return command;
            }
            await using (var enter = Sql("""
                SELECT set_config('app.billing_account_id', @account, true), set_config('app.manual_admin_id', @admin, true),
                    set_config('app.manual_session_id', @session, true)
                """))
            {
                await enter.ExecuteNonQueryAsync();
            }
            // The scope is live: the attempt is visible to it.
            await using (var visible = Sql("SELECT count(*) FROM public.refund_attempts WHERE reservation_id = @reservation"))
            {
                Assert.Equal(1L, (long)(await visible.ExecuteScalarAsync())!);
            }

            await using var forged = Sql(statement);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => forged.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }
}
