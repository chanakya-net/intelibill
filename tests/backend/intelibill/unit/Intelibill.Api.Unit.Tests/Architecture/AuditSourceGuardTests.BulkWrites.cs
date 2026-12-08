using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Intelibill.Api.Unit.Tests.Architecture;

public sealed partial class AuditSourceGuardTests
{
    private static readonly HashSet<string> BulkMutationMethods = new(StringComparer.Ordinal)
    {
        "ExecuteUpdate",
        "ExecuteUpdateAsync",
        "ExecuteDelete",
        "ExecuteDeleteAsync",
    };

    private static readonly HashSet<string> RawSqlMethods = new(StringComparer.Ordinal)
    {
        "ExecuteSql",
        "ExecuteSqlAsync",
        "ExecuteSqlRaw",
        "ExecuteSqlRawAsync",
        "ExecuteSqlInterpolated",
        "ExecuteSqlInterpolatedAsync",
        "FromSql",
        "FromSqlRaw",
        "FromSqlInterpolated",
    };

    private static readonly Dictionary<string, string> BulkWriteAllowlist = new(StringComparer.Ordinal)
    {
        // Audit outbox infrastructure
        ["Intelibill.Infrastructure/Repositories/AuditOutboxRepository.cs::DeleteShippedAsync"] =
            "NotAudited: Shipper drains already-archived audit_outbox rows.",
        ["Intelibill.Infrastructure/Repositories/IdentityAuditOutboxRepository.cs::DeleteShippedAsync"] =
            "NotAudited: Identity shipper drains already-archived identity_audit_outbox rows.",
        ["Intelibill.Infrastructure/Services/Audit/AuditOutboxWriter.cs::WriteAsync"] =
            "Audited: Single-statement autocommit INSERT for AuditedReadFilter downloads and reports (design §3.2 exception).",
        ["Intelibill.Infrastructure/Services/Audit/IdentityAuditOutboxWriter.cs::WriteAsync"] =
            "Audited: Single-statement autocommit INSERT for account-scoped billing downloads in identity_audit_outbox.",

        // Identity, sessions, tokens, realtime leases
        ["Intelibill.Infrastructure/Repositories/AuthSessionRepository.cs::RevokeAllAsync"] =
            "Audited at caller: AuthSessionService and password-change/reset handlers stage identity audit events.",
        ["Intelibill.Infrastructure/Repositories/EmailOwnershipChallengeRepository.cs::InvalidateCredentialsAsync"] =
            "NotAudited: Ephemeral email ownership challenge revocation and pending mail purge.",
        ["Intelibill.Infrastructure/Repositories/PhoneChallengeRepository.cs::DetachUnverifiedPhoneAsync"] =
            "NotAudited: Ephemeral unverified phone challenge cleanup.",
        ["Intelibill.Infrastructure/Repositories/PhoneChallengeRepository.cs::InvalidateCredentialsAsync"] =
            "NotAudited: Ephemeral phone challenge revocation and pending SMS purge.",
        ["Intelibill.Infrastructure/Repositories/RowLocks.cs::RevokeAsync"] =
            "NotAudited: Credential refresh token revocation.",
        ["Intelibill.Infrastructure/Services/Realtime/PostgresRealtimeConnectionRegistry.cs::RemoveAsync"] =
            "NotAudited: Ephemeral SignalR connection lease removal.",
        ["Intelibill.Infrastructure/Services/Realtime/PostgresRealtimeConnectionRegistry.cs::RemoveExpiredAsync"] =
            "NotAudited: Ephemeral SignalR connection lease cleanup.",

        // Background export retention & worker lease heartbeats
        ["Intelibill.Infrastructure/Services/Exports/ExportJobLeaseKeeper.cs::TryRenewAsync"] =
            "NotAudited: Worker lease heartbeat on export_jobs.",
        ["Intelibill.Infrastructure/Services/Exports/ExportJobRetentionWorker.cs::MarkJobsExpiredAsync"] =
            "NotAudited: Scheduled retention expiry of old export_jobs.",
        ["Intelibill.Infrastructure/Services/Exports/TallyExportTracking.cs::ClearExpiredFilesAsync"] =
            "NotAudited: Scheduled retention cleanup of expired tally_export_batches storage keys.",

        // Sequence initializers, idempotency receipts, and no-op row locks
        ["Intelibill.Infrastructure/Repositories/GstReturnPeriodRepository.cs::InsertIfMissingAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for gst_return_periods.",
        ["Intelibill.Infrastructure/Repositories/PostingPeriodRepository.cs::InsertIfMissingAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for posting_periods.",
        ["Intelibill.Infrastructure/Repositories/ItemBarcodeSequenceRepository.cs::GetNextCodeAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for item_barcode_sequences.",
        ["Intelibill.Infrastructure/Repositories/ServiceRepository.cs::AllocateCodeAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for service_code_sequences.",
        ["Intelibill.Infrastructure/Repositories/PurchaseOrderSequenceRepository.cs::GetOrCreateByShopAndYearAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for purchase_order_sequences.",
        ["Intelibill.Infrastructure/Repositories/PurchaseOrderReceiptSequenceRepository.cs::GetOrCreateByShopAndYearAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for purchase_order_receipt_sequences.",
        ["Intelibill.Infrastructure/Services/Invoicing/InvoiceNumberAllocator.cs::ReserveRangeAsync"] =
            "NotAudited: ON CONFLICT DO NOTHING initializer for invoice_sequences.",
        ["Intelibill.Infrastructure/Services/Operations/FinancialOperationExecutor.cs::ExecuteAsync"] =
            "NotAudited: Idempotency operation_receipts reservation and completion.",
        ["Intelibill.Infrastructure/Repositories/PaymentReceiptRepository.cs::LockPartyAndTargetsAsync"] =
            "NotAudited: No-op UPDATE row lock (col = col) on supplier_bills and purchase_receipt_values.",
        ["Intelibill.Infrastructure/Services/SupplierBills/SupplierBillLock.cs::LockBillsAsync"] =
            "NotAudited: No-op UPDATE row lock (col = col) on supplier_bills.",
        ["Intelibill.Infrastructure/Services/SupplierBills/SupplierBillLock.cs::LockLotsAsync"] =
            "NotAudited: No-op UPDATE row lock (col = col) on purchase_receipt_values.",

        // Derived GSTR-2B matches, offline submission intake, and review evidence
        ["Intelibill.Infrastructure/Repositories/Gstr2bRepository.cs::ReplaceMatchesAsync"] =
            "Audited at root: Replaces derived gstr2b_matches during GSTR-2B import/rematch (slice 2c).",
        ["Intelibill.Infrastructure/Repositories/OfflineSubmissionRepository.cs::RecordAsync"] =
            "Audited at root: Idempotent offline_submissions intake CTE (slice 2b).",
        ["Intelibill.Infrastructure/Repositories/LicenseHistoryReviewObservationRepository.cs::RecordAsync"] =
            "NotAudited: Immutable offline licence history review evidence row.",

        // Licensing and billing transport/consent/inbox/outbox/replay stores
        ["Intelibill.Infrastructure/Repositories/ShopRepository.Registrations.cs::PublishRegistrationAsync"] =
            "NotAudited: Licensing shop_registrations and shop_registration_outbox projection.",
        ["Intelibill.Infrastructure/Repositories/ShopRepository.Registrations.cs::ReserveAsync"] =
            "NotAudited: Licensing shop_registrations seed row.",
        ["Intelibill.Infrastructure/Licensing/CoverageExceptionActivationGate.cs::RecordAsync"] =
            "NotAudited: Licensing coverage exception activation receipt.",
        ["Intelibill.Infrastructure/Licensing/EntitlementProjectionStore.cs::ConsumeAsync"] =
            "NotAudited: Signed request replay-protection cache.",
        ["Intelibill.Infrastructure/Licensing/EntitlementProjectionStore.cs::ReplayPriorAsync"] =
            "NotAudited: Licensing entitlement_outbox retry scheduling.",
        ["Intelibill.Infrastructure/Licensing/EntitlementProjectionStore.cs::ReserveInboxAsync"] =
            "NotAudited: Licensing entitlement_snapshot_inbox idempotency receipt.",
        ["Intelibill.Infrastructure/Licensing/MerchantCapacityReservationStore.cs::DecideAsync"] =
            "NotAudited: Licensing capacity reservation receipts and applied_shop_capacity projection.",
        ["Intelibill.Infrastructure/Licensing/MerchantCapacityReservationStore.cs::ReceiveAsync"] =
            "NotAudited: Licensing entitlement_outbox refresh scheduling.",
        ["Intelibill.Infrastructure/Licensing/MerchantCoverageExceptionReceiver.cs::DecideAsync"] =
            "NotAudited: Licensing coverage exception decision and cutoff inbox.",
        ["Intelibill.Infrastructure/Licensing/MerchantCoverageExceptionReceiver.cs::ReceiveAsync"] =
            "NotAudited: Licensing entitlement_outbox refresh scheduling.",
        ["Intelibill.Infrastructure/Licensing/MerchantCoverageTransferReceiver.cs::ReceiveAsync"] =
            "NotAudited: Licensing entitlement_outbox refresh scheduling.",
        ["Intelibill.Infrastructure/Licensing/MerchantCoverageTransferReceiver.cs::RecordAsync"] =
            "NotAudited: Licensing transfer decision inbox.",
        ["Intelibill.Infrastructure/Licensing/MerchantEntitlementDelivery.cs::QueueAsync"] =
            "NotAudited: Licensing entitlement_reconciliation_requests schedule.",
        ["Intelibill.Infrastructure/Licensing/MerchantReductionReservationStore.cs::DecideAsync"] =
            "NotAudited: Licensing reduction reservation receipts and applied_shop_reductions projection.",
        ["Intelibill.Infrastructure/Licensing/MerchantReductionReservationStore.cs::ReceiveReservationAsync"] =
            "NotAudited: Licensing entitlement_outbox refresh scheduling.",
        ["Intelibill.Infrastructure/Licensing/MerchantReductionReservationStore.cs::SaveManifestPageAsync"] =
            "NotAudited: Licensing reduction manifest page and shop inbox.",
        ["Intelibill.Infrastructure/Licensing/OfflineLicenceEvidenceStore.cs::RetainKeyAsync"] =
            "NotAudited: Offline licence public verification key cache.",
        ["Intelibill.Infrastructure/Licensing/OfflineLicenceEvidenceStore.cs::TryInsertPermitAsync"] =
            "NotAudited: Offline licence permit cache.",
        ["Intelibill.Infrastructure/Licensing/ReplacementActivationGate.cs::RecordAsync"] =
            "NotAudited: Licensing coverage replacement activation receipt.",
        ["Intelibill.Infrastructure/Licensing/ShopEnforcementActivationSweep.cs::ActivateOneAsync"] =
            "NotAudited: Licensing reconciliation check schedule.",
        ["Intelibill.Infrastructure/Licensing/ShopRegistrationDelivery.cs::ClaimAsync"] =
            "NotAudited: Licensing shop_registration_outbox lease claim.",
        ["Intelibill.Infrastructure/Licensing/ShopRegistrationDelivery.cs::FinishAsync"] =
            "NotAudited: Licensing shop_registration_outbox delivery outcome.",
        ["Intelibill.Infrastructure/Licensing/SlotActivationGate.cs::RecordAsync"] =
            "NotAudited: Licensing coverage slot activation receipt.",
        ["Intelibill.Infrastructure/Billing/CoverageExceptionConsentStore.cs::SaveAsync"] =
            "NotAudited: Billing consent idempotency receipt.",
        ["Intelibill.Infrastructure/Billing/CoverageSlotConsentStore.cs::SaveAsync"] =
            "NotAudited: Billing consent idempotency receipt.",
        ["Intelibill.Infrastructure/Billing/CoverageTransferShopConsentStore.cs::SaveAsync"] =
            "NotAudited: Billing consent idempotency receipt.",
        ["Intelibill.Infrastructure/Billing/MerchantClosureConsentStore.Confirm.cs::InsertConsentAsync"] =
            "NotAudited: Billing closure consent idempotency receipt.",
        ["Intelibill.Infrastructure/Billing/MerchantClosureConsentStore.Validation.cs::ConsumeValidationAsync"] =
            "NotAudited: Signed request replay-protection cache.",
        ["Intelibill.Infrastructure/Billing/ReplacementConsentStore.cs::SaveAsync"] =
            "NotAudited: Billing replacement consent idempotency receipt.",
        ["Intelibill.Infrastructure/Billing/ShopAffiliationConsentStore.cs::RecordAsync"] =
            "NotAudited: Billing affiliation consent idempotency receipt.",
        ["Intelibill.Infrastructure/Billing/ShopAffiliationDelivery.cs::DeliverAsync"] =
            "NotAudited: Billing affiliation delivery receipt.",
        ["Intelibill.Infrastructure/Billing/TrialActivationConsentStore.cs::RecordAsync"] =
            "NotAudited: Billing trial activation consent receipt.",
        ["Intelibill.Infrastructure/Billing/TrialActivationDelivery.cs::TryDeliverAsync"] =
            "NotAudited: Billing trial activation delivery receipt.",
    };

    [Fact]
    public void EveryBulkOrRawSqlWriteCall_IsExplicitlyClassifiedInAllowlist()
    {
        var merchantSrc = Path.Combine(FindRepoRoot(), "src/backend/intelibill");
        var migrationsDir = $"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}";
        var objDir = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        var binDir = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";

        var sources = Directory.GetFiles(merchantSrc, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(migrationsDir, StringComparison.Ordinal))
            .Where(path => !path.Contains(objDir, StringComparison.Ordinal))
            .Where(path => !path.Contains(binDir, StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => (Path: Path.GetRelativePath(merchantSrc, path).Replace('\\', '/'), Content: File.ReadAllText(path)))
            .ToArray();

        var discovered = FindBulkAndSqlWriteSites(sources);

        var unclassified = discovered.Except(BulkWriteAllowlist.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var stale = BulkWriteAllowlist.Keys.Except(discovered, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(
            unclassified.Count == 0,
            "Unclassified ExecuteUpdate/ExecuteDelete/SQL-write call sites (must be audited or explicitly allowlisted):\n"
            + string.Join("\n", unclassified));
        Assert.True(
            stale.Count == 0,
            "Stale entries in BulkWriteAllowlist (update allowlist when removing bulk writes):\n"
            + string.Join("\n", stale));
        Assert.All(BulkWriteAllowlist.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    [Fact]
    public void BulkWriteSqlVerbGuard_CatchesUnlistedWritesAndIgnoresReadOnlySql()
    {
        const string sample = """
            public sealed class SampleRepo
            {
                public Task BulkUpdate() => db.Items.ExecuteUpdateAsync(s => s);
                public Task BulkDelete() => db.Items.ExecuteDeleteAsync();
                public Task DirectInsert() => db.Database.ExecuteSqlAsync($"INSERT INTO items VALUES (1)");
                public Task CteInsert() => db.Database.ExecuteSqlAsync($"WITH x AS (SELECT 1) INSERT INTO items SELECT * FROM x");
                public Task DirectDelete() => db.Database.ExecuteSqlRawAsync("DELETE FROM items WHERE id = 1");
                public Task DynamicSql(string sql) => db.Database.ExecuteSqlRawAsync(sql);
                public Task ReadLock() => db.Items.FromSql($"SELECT * FROM items FOR UPDATE");
                public Task SetConfig() => db.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', '5s', true)");
                public Task ReadOnlyTx() => db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
                public Task RecursiveRead() => db.Items.FromSql($"WITH RECURSIVE r AS (SELECT 1) SELECT * FROM r");
            }
            """;

        var sites = FindBulkAndSqlWriteSites([("SampleRepo.cs", sample)]);

        Assert.Contains("SampleRepo.cs::BulkUpdate", sites);
        Assert.Contains("SampleRepo.cs::BulkDelete", sites);
        Assert.Contains("SampleRepo.cs::DirectInsert", sites);
        Assert.Contains("SampleRepo.cs::CteInsert", sites);
        Assert.Contains("SampleRepo.cs::DirectDelete", sites);
        Assert.Contains("SampleRepo.cs::DynamicSql", sites);

        Assert.DoesNotContain("SampleRepo.cs::ReadLock", sites);
        Assert.DoesNotContain("SampleRepo.cs::SetConfig", sites);
        Assert.DoesNotContain("SampleRepo.cs::ReadOnlyTx", sites);
        Assert.DoesNotContain("SampleRepo.cs::RecursiveRead", sites);
    }

    private static HashSet<string> FindBulkAndSqlWriteSites(IReadOnlyList<(string Path, string Content)> sources)
    {
        var sites = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (path, content) in sources)
        {
            var root = CSharpSyntaxTree.ParseText(content).GetCompilationUnitRoot();
            foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var methodName = ExtractInvokedMethodName(invocation);
                if (methodName is null)
                {
                    continue;
                }

                var isWrite = BulkMutationMethods.Contains(methodName)
                    || (RawSqlMethods.Contains(methodName) && IsSqlWriteInvocation(invocation));

                if (!isWrite)
                {
                    continue;
                }

                var owner = FindEnclosingMemberName(invocation);
                sites.Add($"{path}::{owner}");
            }
        }

        return sites;
    }

    private static bool IsSqlWriteInvocation(InvocationExpressionSyntax invocation)
    {
        var firstArg = invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression;
        if (firstArg is null)
        {
            return false;
        }

        var sqlText = TryExtractLiteralSql(firstArg);
        if (sqlText is null)
        {
            // Non-literal SQL cannot be proven read-only; fail closed and require allowlist review.
            return true;
        }

        var trimmed = LeadingSqlCommentsRegex().Replace(sqlText, string.Empty).TrimStart();
        if (LeadingWriteVerbRegex().IsMatch(trimmed))
        {
            return true;
        }

        return LeadingWithRegex().IsMatch(trimmed) && CteWriteVerbRegex().IsMatch(trimmed);
    }

    private static string? TryExtractLiteralSql(ExpressionSyntax expression) =>
        expression switch
        {
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) =>
                literal.Token.ValueText,
            InterpolatedStringExpressionSyntax interpolated =>
                ExtractInterpolatedText(interpolated),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) =>
                TryExtractLiteralSql(binary.Left) is { } left && TryExtractLiteralSql(binary.Right) is { } right
                    ? left + right
                    : null,
            _ => null,
        };

    private static string ExtractInterpolatedText(InterpolatedStringExpressionSyntax interpolated)
    {
        var sb = new StringBuilder();
        foreach (var content in interpolated.Contents)
        {
            if (content is InterpolatedStringTextSyntax text)
            {
                sb.Append(text.TextToken.ValueText);
            }
            else
            {
                sb.Append(" {param} ");
            }
        }

        return sb.ToString();
    }

    private static string? ExtractInvokedMethodName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            GenericNameSyntax generic => generic.Identifier.Text,
            _ => null,
        };

    private static string FindEnclosingMemberName(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is MethodDeclarationSyntax method)
            {
                return method.Identifier.Text;
            }

            if (current is LocalFunctionStatementSyntax local)
            {
                return local.Identifier.Text;
            }

            if (current is ConstructorDeclarationSyntax ctor)
            {
                return ctor.Identifier.Text;
            }
        }

        return "<top-level>";
    }

    [GeneratedRegex(@"^(?:\s|--[^\n]*\n|/\*[\s\S]*?\*/)+", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingSqlCommentsRegex();

    [GeneratedRegex(@"^(?:INSERT|UPDATE|DELETE|MERGE|TRUNCATE)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeadingWriteVerbRegex();

    [GeneratedRegex(@"^WITH\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeadingWithRegex();

    [GeneratedRegex(
        @"\b(?:INSERT\s+INTO|UPDATE\s+\S+\s+SET|DELETE\s+FROM|MERGE\s+INTO)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CteWriteVerbRegex();
}
