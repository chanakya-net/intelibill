using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A capacity quote, reduction preview and scheduled reduction each write their header columns, snapshot and shop rows
/// from one object. These assertions read them back and prove they still agree, which the dropped capacity-change
/// triggers used to recompute on every insert, and that each shop row is keyed to its header's replay id.
/// </summary>
internal static class CapacityChangeEvidenceAssertions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task AssertQuoteWrittenFromSnapshotAsync(NpgsqlConnectionStringBuilder owner, Guid account, Guid quote)
    {
        var row = await ReadAsync(owner, $"""
            SELECT json_build_object('snapshot', q.snapshot, 'accountId', q.account_id, 'quoteId', q.quote_id,
                'termId', q.term_id, 'outcome', q.outcome, 'amountPaise', q.amount_paise,
                'purchasedGrossPaise', q.purchased_gross_paise, 'targetGrossPaise', q.target_gross_paise,
                'priorCapacity', q.prior_capacity, 'targetCapacity', q.target_capacity, 'shopCount', q.shop_count,
                'shopHash', q.shop_hash, 'snapshotHash', q.snapshot_hash, 'createdAt', q.created_at, 'expiresAt', q.expires_at,
                'shops', {ShopIds("capacity_change_quote_shops", "quote_id", "q")})::text
            FROM public.capacity_change_quotes q WHERE q.account_id = '{account:D}' AND q.quote_id = '{quote:D}'
            """);
        var s = row.GetProperty("snapshot").Deserialize<CapacityChangeQuoteV1>(Json)!;
        Assert.Equal(s.SnapshotHash, CapacityChangeQuotesV1.SnapshotHash(s));
        Assert.Equal("INR", s.Currency);
        AssertColumns(row, ("accountId", s.AccountId), ("quoteId", s.QuoteId), ("termId", s.TermId), ("outcome", s.Outcome),
            ("amountPaise", s.AmountPaise), ("purchasedGrossPaise", s.PurchasedGrossPaise), ("targetGrossPaise", s.TargetGrossPaise),
            ("priorCapacity", s.PriorCapacity), ("targetCapacity", s.TargetCapacity), ("shopCount", s.ShopCount),
            ("shopHash", s.ShopHash), ("snapshotHash", s.SnapshotHash), ("createdAt", s.CreatedAt), ("expiresAt", s.ExpiresAt));
        AssertShops(row, s.ShopCount, s.ShopHash);
    }

    internal static async Task AssertPreviewWrittenFromSnapshotAsync(NpgsqlConnectionStringBuilder owner, Guid account,
        Guid preview)
    {
        var row = await ReadAsync(owner, $"""
            SELECT json_build_object('snapshot', p.snapshot, 'accountId', p.account_id, 'previewId', p.preview_id,
                'termId', p.term_id, 'amountPaise', p.amount_paise, 'priorCapacity', p.prior_capacity,
                'targetCapacity', p.target_capacity, 'sourceShopCount', p.source_shop_count,
                'sourceShopHash', p.source_shop_hash, 'sourceHash', p.source_hash, 'currentStartsAt', p.current_starts_at,
                'currentPaidThrough', p.current_paid_through, 'renewalEndsAt', p.renewal_ends_at,
                'snapshotHash', p.snapshot_hash, 'createdAt', p.created_at, 'expiresAt', p.expires_at,
                'shops', {ShopIds("capacity_reduction_preview_shops", "preview_id", "p")})::text
            FROM public.capacity_reduction_previews p WHERE p.account_id = '{account:D}' AND p.preview_id = '{preview:D}'
            """);
        var s = row.GetProperty("snapshot").Deserialize<CapacityReductionPreviewV1>(Json)!;
        Assert.Equal(s.SnapshotHash, CapacityReductionsV1.PreviewSnapshotHash(s));
        AssertColumns(row, ("accountId", s.AccountId), ("previewId", s.PreviewId), ("termId", s.TermId),
            ("amountPaise", s.AmountPaise), ("priorCapacity", s.PriorCapacity), ("targetCapacity", s.TargetCapacity),
            ("sourceShopCount", s.SourceShopCount), ("sourceShopHash", s.SourceShopHash), ("sourceHash", s.SourceHash),
            ("currentStartsAt", s.CurrentStartsAt), ("currentPaidThrough", s.CurrentPaidThrough),
            ("renewalEndsAt", s.RenewalEndsAt), ("snapshotHash", s.SnapshotHash), ("createdAt", s.CreatedAt),
            ("expiresAt", s.ExpiresAt));
        AssertShops(row, s.SourceShopCount, s.SourceShopHash);
    }

    internal static async Task AssertScheduleWrittenFromSnapshotAsync(NpgsqlConnectionStringBuilder owner, Guid account,
        Guid schedule)
    {
        var row = await ReadAsync(owner, $"""
            SELECT json_build_object('snapshot', s.snapshot, 'accountId', s.account_id, 'scheduleId', s.schedule_id,
                'previewId', s.preview_id, 'termId', s.term_id, 'amountPaise', s.amount_paise,
                'targetCapacity', s.target_capacity, 'targetMemberAllowance', s.target_member_allowance,
                'sourceShopCount', s.source_shop_count, 'sourceShopHash', s.source_shop_hash,
                'retainedShopCount', s.retained_shop_count, 'retainedShopHash', s.retained_shop_hash,
                'sourceHash', s.source_hash, 'effectiveAt', s.effective_at, 'renewalEndsAt', s.renewal_ends_at,
                'snapshotHash', s.snapshot_hash, 'createdAt', s.created_at,
                'shops', {ShopIds("scheduled_capacity_reduction_shops", "schedule_id", "s")},
                'retained', {ShopIds("scheduled_capacity_reduction_shops", "schedule_id", "s", "AND c.retained")},
                'fitting', (SELECT bool_and(c.active_members BETWEEN 1 AND s.target_member_allowance)
                    FROM public.scheduled_capacity_reduction_shops c WHERE c.account_id = s.account_id
                        AND c.schedule_id = s.schedule_id AND c.retained),
                'preview', (SELECT p.snapshot FROM public.capacity_reduction_previews p
                    WHERE p.account_id = s.account_id AND p.preview_id = s.preview_id))::text
            FROM public.scheduled_capacity_reductions s WHERE s.account_id = '{account:D}' AND s.schedule_id = '{schedule:D}'
            """);
        var s = row.GetProperty("snapshot").Deserialize<ScheduledCapacityReductionV1>(Json)!;
        var p = row.GetProperty("preview").Deserialize<CapacityReductionPreviewV1>(Json)!;
        Assert.Equal(s.SnapshotHash, CapacityReductionsV1.ScheduleSnapshotHash(s));
        AssertColumns(row, ("accountId", s.AccountId), ("scheduleId", s.ScheduleId), ("previewId", p.PreviewId),
            ("termId", p.TermId), ("amountPaise", p.AmountPaise), ("targetCapacity", p.TargetCapacity),
            ("targetMemberAllowance", p.TargetMemberAllowance), ("sourceShopCount", p.SourceShopCount),
            ("sourceShopHash", p.SourceShopHash), ("retainedShopCount", s.RetainedShopCount),
            ("retainedShopHash", s.RetainedShopHash), ("sourceHash", p.SourceHash), ("effectiveAt", p.CurrentPaidThrough),
            ("renewalEndsAt", p.RenewalEndsAt), ("snapshotHash", s.SnapshotHash), ("createdAt", s.CreatedAt));
        Assert.InRange(s.CreatedAt, p.CreatedAt, p.ExpiresAt.AddTicks(-1));
        Assert.True(row.GetProperty("fitting").GetBoolean());
        AssertShops(row, s.SourceShopCount, s.SourceShopHash);
        AssertShops(row, s.RetainedShopCount, s.RetainedShopHash, "retained");
    }

    /// <summary>Each shop table keys its rows to the header's (account, id, replay) with a deferrable foreign key.</summary>
    internal static async Task AssertShopsKeyedToHeaderReplayAsync(NpgsqlConnectionStringBuilder owner)
    {
        var keys = (string?)await LicensingPostgreSqlFixture.ReadScalarAsync(owner, """
            SELECT string_agg(c.conname || ':' || pg_get_constraintdef(c.oid), E'\n' ORDER BY c.conname)
            FROM pg_constraint c
            WHERE c.contype = 'f' AND c.conrelid IN ('public.capacity_change_quote_shops'::regclass,
                'public.capacity_reduction_preview_shops'::regclass, 'public.scheduled_capacity_reduction_shops'::regclass)
                AND c.confrelid IN ('public.capacity_change_quotes'::regclass, 'public.capacity_reduction_previews'::regclass,
                    'public.scheduled_capacity_reductions'::regclass)
            """);
        Assert.Equal(string.Join('\n',
            "capacity_change_quote_shops_quote_replay_fkey:FOREIGN KEY (account_id, quote_id, replay_id) "
                + "REFERENCES capacity_change_quotes(account_id, quote_id, replay_id) DEFERRABLE INITIALLY DEFERRED",
            "capacity_reduction_preview_shops_preview_replay_fkey:FOREIGN KEY (account_id, preview_id, replay_id) "
                + "REFERENCES capacity_reduction_previews(account_id, preview_id, replay_id) DEFERRABLE INITIALLY DEFERRED",
            "scheduled_capacity_reduction_shops_schedule_replay_fkey:FOREIGN KEY (account_id, schedule_id, replay_id) "
                + "REFERENCES scheduled_capacity_reductions(account_id, schedule_id, replay_id) DEFERRABLE INITIALLY DEFERRED"),
            keys);
    }

    private static string ShopIds(string table, string key, string header, string filter = "") => $"""
        (SELECT coalesce(json_agg(c.shop_id ORDER BY c.shop_id), '[]') FROM public.{table} c
            WHERE c.account_id = {header}.account_id AND c.{key} = {header}.{key} AND c.replay_id = {header}.replay_id {filter})
        """;

    private static async Task<JsonElement> ReadAsync(NpgsqlConnectionStringBuilder owner, string sql)
    {
        var text = (string?)await LicensingPostgreSqlFixture.ReadScalarAsync(owner, sql);
        Assert.NotNull(text);
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static void AssertColumns(JsonElement row, params (string Column, object? Expected)[] columns)
    {
        foreach (var (column, expected) in columns)
        {
            var actual = row.GetProperty(column);
            object? read = expected switch
            {
                null => actual.ValueKind == JsonValueKind.Null ? null : actual.GetRawText(),
                Guid => actual.GetGuid(),
                string => actual.GetString(),
                int => actual.GetInt32(),
                long => actual.GetInt64(),
                DateTimeOffset => actual.GetDateTimeOffset(),
                _ => throw new ArgumentOutOfRangeException(nameof(columns), column),
            };
            Assert.True(Equals(expected, read), $"{column}: expected {expected}, stored {read}");
        }
    }

    private static void AssertShops(JsonElement row, int count, string hash, string property = "shops")
    {
        var shops = row.GetProperty(property).EnumerateArray().Select(shop => shop.GetGuid()).ToArray();
        Assert.Equal(count, shops.Length);
        Assert.Equal(hash, CheckoutOrdersV1.ShopHash(shops));
    }
}
