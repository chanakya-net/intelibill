using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class TenantRowLevelSecurityTests
{
    private static readonly string[] Gstr2bTables =
        ["gstr2b_imports", "gstr2b_lines", "gstr2b_matches", "gstr2b_match_cases", "gstr2b_match_case_events"];

    [Fact]
    public async Task Gstr2bTables_HideForeignShopAndRefuseForeignInsertion()
    {
        using var client = CreateClient();
        var (victim, _) = await CreateShopWithTokenAsync(client, "gstr2b-victim");
        var (attacker, _) = await CreateShopWithTokenAsync(client, "gstr2b-attacker");
        var statement = await SeedGstr2bAsync(victim);

        await using var foreign = await OpenScopedAsync(attacker);
        await using var own = await OpenScopedAsync(victim);
        foreach (var table in Gstr2bTables)
        {
            await using var foreignCount = new NpgsqlCommand($"select count(*) from {table} where shop_id = @victim", foreign);
            foreignCount.Parameters.AddWithValue("victim", victim);
            Assert.Equal(0L, await foreignCount.ExecuteScalarAsync());

            await using var ownCount = new NpgsqlCommand($"select count(*) from {table} where shop_id = @victim", own);
            ownCount.Parameters.AddWithValue("victim", victim);
            Assert.Equal(1L, await ownCount.ExecuteScalarAsync());
        }

        await using var insert = new NpgsqlCommand("""
            insert into gstr2b_imports (
                id, shop_id, recipient_gstin, return_period, import_version, is_current, source_format, content_sha256,
                raw_document, document_count, total_taxable, total_igst, total_cgst, total_sgst, total_cess, created_at,
                imported_by, imported_at, last_matched_at)
            values (
                @id, @victim, @gstin, 202612, 1, true, 1, repeat('a', 64),
                '{}', 0, 0, 0, 0, 0, 0, now(), @actor, now(), now())
            """, foreign);
        insert.Parameters.AddWithValue("id", Guid.NewGuid());
        insert.Parameters.AddWithValue("victim", victim);
        insert.Parameters.AddWithValue("gstin", statement.RecipientGstin);
        insert.Parameters.AddWithValue("actor", statement.ImportedBy);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task Gstr2bEvidence_RejectsMutationAndRegistrationMismatch()
    {
        using var client = CreateClient();
        var (shop, _) = await CreateShopWithTokenAsync(client, "gstr2b-evidence");
        var statement = await SeedGstr2bAsync(shop);
        await using var own = await OpenScopedAsync(shop);

        foreach (var table in new[] { "gstr2b_lines", "gstr2b_match_case_events" })
        {
            await using var update = new NpgsqlCommand($"update {table} set updated_at = now() where shop_id = @shop", own);
            update.Parameters.AddWithValue("shop", shop);
            var updateError = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, updateError.SqlState);

            await using var delete = new NpgsqlCommand($"delete from {table} where shop_id = @shop", own);
            delete.Parameters.AddWithValue("shop", shop);
            var deleteError = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, deleteError.SqlState);
        }

        await using var otherRegistration = new NpgsqlCommand("""
            update gstr2b_matches
                set recipient_gstin = @other
                where import_id = @import
            """, own);
        otherRegistration.Parameters.AddWithValue("other", TestTaxProfile.NewGstin());
        otherRegistration.Parameters.AddWithValue("import", statement.Id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => otherRegistration.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private async Task<Gstr2bImport> SeedGstr2bAsync(Guid shop)
#pragma warning restore CA1506
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var database = services.GetRequiredService<ApplicationDbContext>();
        var repository = services.GetRequiredService<IGstr2bRepository>();
        await using var tx = await database.Database.BeginTransactionAsync();
        await services.GetRequiredService<ITenantWriteScope>().EnterAsync(shop);

        var key = new Gstr2bPeriodKey(shop, TestTaxProfile.NewGstin(), new GstReturnMonth(202610));
        var actor = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 11, 15, 0, 0, 0, TimeSpan.Zero);
        var import = Gstr2bImport.Create(
            key,
            1,
            (Gstr2bSourceFormat.Json, "1", null),
            (new string('a', 64), "{}"),
            (1, new Gstr2bAmounts(100, 0, 9, 9, 0)),
            (actor, at));
        var line = Gstr2bLine.Create(import, new Gstr2bDocumentData(Gstr2bSection.B2b, Gstr2bDocumentKind.Invoice,
            TestTaxProfile.NewGstin(), null, null, null, "INV-1", new DateOnly(2026, 10, 1), null, null, 118, "29",
            false, Gstr2bItcAvailability.Available, null, import.Totals, null, null));
        var matchKey = Assert.IsType<string>(line.MatchKey);
        var match = Gstr2bMatch.Create(import, matchKey, Gstr2bMatchOutcome.OnlyIn2B, (line.Id, null),
            (Gstr2bDifference.None, default), false);
        var item = Gstr2bMatchCase.Open(key, matchKey, Gstr2bMatchOutcome.OnlyIn2B, (line.Id, null), line.SupplierGstin, (actor, at));
        Assert.False(item.FlagSupplier("Verify invoice", actor, at).IsError);
        var audit = Gstr2bMatchCaseEvent.Record(item, (Gstr2bCaseAction.FlagSupplier, Gstr2bCaseStatus.Open),
            (actor, "Verify invoice"), null, null, at);
        repository.AddImport(import, [line]);
        await repository.ReplaceMatchesAsync(key, import.Id, [match], TestContext.Current.CancellationToken);
        repository.AddCase(item);
        repository.AddCaseEvent(audit);
        await database.SaveChangesAsync();
        await tx.CommitAsync();
        return import;
    }
}
