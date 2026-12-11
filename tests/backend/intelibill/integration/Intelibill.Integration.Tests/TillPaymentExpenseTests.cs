using Intelibill.Tests.Fixtures;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Application.Features.Tills;
using static Intelibill.Integration.Tests.TillTestContext;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class TillPaymentExpenseTests(PostgreSqlTestFixture fixture)
#pragma warning restore CA1506
{
    [Fact]
    public async Task RealSourceWins_CloseWaitsAndRejectsStaleBoundary()
    {
        await using var setup = await ArrangeAsync();
        await using var barrier = await TillPostgresBarrier.CreateAsync(
            setup.Factory.MigratorConnectionString,
            "till_movements",
            setup.Shop);
        var posting = setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", setup.Payment());
        var sourcePid = await barrier.WaitForArrivalAsync();
        var closing = setup.Client.PostAsJsonAsync(
            $"/api/tills/sessions/{setup.Session.Id}/close",
            new { countedCash = 1000m, expectedVersion = setup.Session.Version, operationKey = "source-before-close" });
        await barrier.WaitForBlockedByAsync(sourcePid);
        Assert.False(posting.IsCompleted);
        Assert.False(closing.IsCompleted);
        await barrier.ReleaseAsync();
        using var source = await posting.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(source.IsSuccessStatusCode, await source.Content.ReadAsStringAsync());
        using var closed = await closing.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Contains("Till.VersionConflict", await closed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Single(await setup.App.Db.TillMovements.Where(x => x.SessionId == setup.Session.Id).ToArrayAsync());
        Assert.False(await setup.App.Db.TillCloses.AnyAsync(x => x.SessionId == setup.Session.Id));
    }

    [Fact]
    public async Task UnknownPaymentTender_EnabledRejected()
    {
        await using var setup = await ArrangeAsync();
        var request = setup.Payment();
        request.Remove("method");
        using var result = await setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", request);
        Assert.Contains("Till.TenderRequired", await result.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await setup.App.Db.PaymentReceipts.AnyAsync(x => x.ShopId == setup.Shop));
    }

    [Fact]
    public async Task CustomerCollection_AddsCashOnce()
    {
        await using var setup = await ArrangeAsync();
        var request = setup.Payment();
        using var posted = await setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", request);
        posted.EnsureSuccessStatusCode();
        using var replay = await setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", request);
        replay.EnsureSuccessStatusCode();
        var movement = Assert.Single(await setup.App.Db.TillMovements.Where(x => x.ShopId == setup.Shop).ToArrayAsync());
        Assert.Equal(200m, movement.SignedAmount);
        Assert.Equal(TillMovementSource.CustomerPayment, movement.SourceType);
    }

    [Fact]
    public async Task PaymentReversal_NoPhysicalMovementDoesNotTouchCash()
    {
        await using var setup = await ArrangeAsync();
        using var posted = await setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", setup.Payment());
        posted.EnsureSuccessStatusCode();
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("receiptId").GetGuid();
        using var reversed = await setup.Client.PostAsJsonAsync(
            $"/api/payments/{id}/reversal",
            new
            {
                reason = "Bookkeeping duplicate",
                operationKey = "reverse",
                settlementEvidence = new
                {
                    disposition = "NoPhysicalMovement",
                    reason = "Money retained as customer credit"
                }
            });
        reversed.EnsureSuccessStatusCode();
        var stored = await setup.App.Db.PaymentReversals.SingleAsync(x => x.ShopId == setup.Shop);
        Assert.Equal(TillSettlementDisposition.NoPhysicalMovement, stored.SettlementEvidence!.Disposition);
        Assert.Equal("Money retained as customer credit", stored.SettlementEvidence.Reason);
        Assert.Single(await setup.App.Db.TillMovements.Where(x => x.ShopId == setup.Shop).ToArrayAsync());
    }

    [Fact]
    public async Task CustomerRefund_UsesActualTender()
    {
        await using var setup = await ArrangeAsync();
        using var posted = await setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", setup.Payment());
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("receiptId").GetGuid();
        using var reversed = await setup.Client.PostAsJsonAsync(
            $"/api/payments/{id}/reversal",
            new
            {
                reason = "Refund received",
                operationKey = "reverse",
                till = new { sessionId = setup.Session.Id },
                settlementEvidence = new
                {
                    disposition = "MoneyPaid",
                    reason = "Refund via UPI",
                    tender = new
                    {
                        method = "Upi",
                        appliedAmount = 200m
                    }
                }
            });
        reversed.EnsureSuccessStatusCode();
        var movement = await setup.App.Db.TillMovements.SingleAsync(
            x => x.ShopId == setup.Shop && x.SourceType == TillMovementSource.CustomerPaymentReversal);
        Assert.Equal(-200m, movement.SignedAmount);
        Assert.Equal(ReceiptTenderMethod.Upi, movement.Method);
    }

    [Fact]
    public async Task ExpenseCorrection_DoesNotAssumeRecovery()
    {
        await using var setup = await ArrangeAsync();
        var request = setup.Expense();
        using var posted = await setup.Client.PostAsJsonAsync("/api/expenses", request);
        posted.EnsureSuccessStatusCode();
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        request.Remove("tenderLine");
        request.Remove("till");
        request["amount"] = 50m;
        request["operationKey"] = "correct";
        using var corrected = await setup.Client.PostAsJsonAsync($"/api/expenses/{id}/correct", request);
        Assert.Contains("Till.SettlementEvidenceRequired", await corrected.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False((await setup.App.Db.Expenses.SingleAsync(x => x.Id == id)).IsVoided);
    }

    [Theory]
    [InlineData("MoneyPaid", 150, -50)]
    [InlineData("MoneyReceived", 50, 50)]
    public async Task ExpenseCorrectionExplicitDelta_DirectionAndAmountValidated(string disposition, decimal amount, decimal expectedDelta)
    {
        await using var setup = await ArrangeAsync();
        using var posted = await setup.Client.PostAsJsonAsync("/api/expenses", setup.Expense());
        posted.EnsureSuccessStatusCode();
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var request = setup.Expense();
        request.Remove("tenderLine");
        request["amount"] = amount;
        request[
            "settlementEvidence"] = new JsonObject
            {
                [
                "disposition"] = disposition,
                [
                    "reason"] = "Actual delta settlement",
                ["tender"] = new JsonObject { ["method"] = "Cash", ["appliedAmount"] = 49m }
            };
        using var invalid = await setup.Client.PostAsJsonAsync($"/api/expenses/{id}/correct", request);
        Assert.Contains("Till.TenderAmountMismatch", await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        request["settlementEvidence"]!["tender"]!["appliedAmount"] = 50m;
        using var corrected = await setup.Client.PostAsJsonAsync($"/api/expenses/{id}/correct", request);
        corrected.EnsureSuccessStatusCode();
        var movement = await setup.App.Db.TillMovements.SingleAsync(
            x => x.ShopId == setup.Shop && x.SourceType == TillMovementSource.ExpenseCorrection);
        Assert.Equal(expectedDelta, movement.SignedAmount);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SupplierPaymentAndExpense_OnlyOneOutflow_AndActualRecoveryUsesNewTender()
#pragma warning restore CA1506
    {
        await using var setup = await ArrangeAsync();
        var supplier = Supplier.Create(
            setup.Shop,
            "Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        setup.App.Db.Suppliers.Add(supplier);
        await setup.App.Db.SaveChangesAsync();
        using var posted = await setup.Client.PostAsJsonAsync($"/api/suppliers/{supplier.Id}/payments", setup.Payment());
        posted.EnsureSuccessStatusCode();
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("receiptId").GetGuid();
        var receipt = await setup.App.Db.PaymentReceipts.SingleAsync(x => x.Id == id);
        var expense = await setup.App.Db.Expenses.SingleAsync(x => x.Id == receipt.ExpenseId);
        Assert.Equal(ExpenseTreatment.SupplierSettlement, expense.Treatment);
        Assert.Null(expense.SettlementEvidence);
        var movement = Assert.Single(await setup.App.Db.TillMovements.Where(x => x.ShopId == setup.Shop).ToArrayAsync());
        Assert.Equal(-200m, movement.SignedAmount);
        Assert.Equal(id, movement.SourceId);
        using var correction = await setup.Client.PostAsJsonAsync($"/api/expenses/{expense.Id}/correct", setup.Expense());
        Assert.Contains(
            "Expense.SupplierSettlementCorrectionRefused",
            await correction.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
        using var reversed = await setup.Client.PostAsJsonAsync(
            $"/api/payments/{id}/reversal",
            new
            {
                reason = "Supplier returned funds",
                operationKey = "recover",
                till = new { sessionId = setup.Session.Id },
                settlementEvidence = new
                {
                    disposition = "MoneyReceived",
                    reason = "Recovered via UPI",
                    tender = new
                    {
                        method = "Upi",
                        appliedAmount = 200m
                    }
                }
            });
        reversed.EnsureSuccessStatusCode();
        var recovery = await setup.App.Db.TillMovements.SingleAsync(
            x => x.ShopId == setup.Shop && x.SourceType == TillMovementSource.SupplierPaymentReversal);
        Assert.Equal(200m, recovery.SignedAmount);
        Assert.Equal(ReceiptTenderMethod.Upi, recovery.Method);
        Assert.Equal(2, await setup.App.Db.TillMovements.CountAsync(x => x.ShopId == setup.Shop));
        setup.App.Db.ChangeTracker.Clear();
        Assert.True((await setup.App.Db.Expenses.SingleAsync(x => x.Id == expense.Id)).IsVoided);
    }

    [Theory]
    [InlineData("MoneyReceived", 200, "Till.SettlementDirectionInvalid")]
    [InlineData("MoneyPaid", 199, "Till.TenderAmountMismatch")]
    [InlineData(null, 200, "Till.SettlementEvidenceRequired")]
    public async Task Reversal_InvalidOrAbsentEvidence_LeavesSourceUnchanged(string? disposition, decimal amount, string code)
    {
        await using var setup = await ArrangeAsync();
        using var posted = await setup.Client.PostAsJsonAsync($"/api/customers/{setup.Customer}/payments", setup.Payment());
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("receiptId").GetGuid();
        var request = new JsonObject
        {
            [
            "reason"] = "Correction",
            ["operationKey"] = "reverse",
            ["till"] = new JsonObject { ["sessionId"] = setup.Session.Id }
        };
        if (disposition is not null)
        {
            request[
                "settlementEvidence"] = new JsonObject
                {
                    [
                    "disposition"] = disposition,
                    [
                        "reason"] = "Physical refund",
                    ["tender"] = new JsonObject { ["method"] = "Cash", ["appliedAmount"] = amount }
                };
        }

        using var reversed = await setup.Client.PostAsJsonAsync($"/api/payments/{id}/reversal", request);
        Assert.Contains(code, await reversed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await setup.App.Db.PaymentReversals.AnyAsync(x => x.ShopId == setup.Shop));
        Assert.Single(await setup.App.Db.CustomerLedgerEntries.Where(x => x.ShopId == setup.Shop).ToArrayAsync());
        Assert.Single(await setup.App.Db.TillMovements.Where(x => x.ShopId == setup.Shop).ToArrayAsync());
    }

    [Fact]
    public async Task Expense_NoMovementPersistsHistoricalEvidence_AndMetadataCorrectionAddsNoCash()
    {
        await using var setup = await ArrangeAsync();
        var request = setup.Expense();
        request.Remove("tenderLine");
        request.Remove("till");
        request["expenseDate"] = "2026-10-15";
        request[
            "settlementEvidence"] = new JsonObject { ["disposition"] = "NoPhysicalMovement", ["reason"] = "Historical bookkeeping only" };
        using var posted = await setup.Client.PostAsJsonAsync("/api/expenses", request);
        posted.EnsureSuccessStatusCode();
        var id = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var expense = await setup.App.Db.Expenses.SingleAsync(x => x.Id == id);
        Assert.Equal("Historical bookkeeping only", expense.SettlementEvidence!.Reason);
        request["operationKey"] = "metadata";
        request["paidTo"] = "Corrected landlord name";
        using var corrected = await setup.Client.PostAsJsonAsync($"/api/expenses/{id}/correct", request);
        corrected.EnsureSuccessStatusCode();
        using var replay = await setup.Client.PostAsJsonAsync($"/api/expenses/{id}/correct", request);
        replay.EnsureSuccessStatusCode();
        Assert.Equal(await corrected.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.False(await setup.App.Db.TillMovements.AnyAsync(x => x.ShopId == setup.Shop));
        Assert.Equal(2, await setup.App.Db.Expenses.CountAsync(x => x.ShopId == setup.Shop));
        var immutable = await Assert.ThrowsAsync<PostgresException>(
            () => setup.App.Db.Database.ExecuteSqlAsync($"UPDATE expenses SET settlement_evidence=NULL WHERE id={id}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, immutable.SqlState);
    }
}
