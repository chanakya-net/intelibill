using Intelibill.Tests.Fixtures;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class DirectoryQueryBudgetTests
{
    [Fact]
    public async Task DirectorySearchLength_IsValidated_AndDefaultsAreBounded()
    {
        await Seed();
        foreach (var party in new[] { "customers", "suppliers" })
        {
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await _client.GetAsync($"/api/{party}/directory?search={new string('x', 201)}")).StatusCode);
            var page = await Get($"/api/{party}/directory");
            Assert.Equal(1, page.GetProperty("pageNumber").GetInt32());
            Assert.Equal(20, page.GetProperty("pageSize").GetInt32());
            Assert.Equal(20, page.GetProperty("items").GetArrayLength());
        }
    }

    [Fact]
    public async Task DirectoryAndIdReads_RejectSuspendedLiveMembership()
    {
        await Seed(1);
        await using var db = Owner();
        var customer = await db.Customers.SingleAsync(p => p.ShopId == _shop);
        var supplier = await db.Suppliers.SingleAsync(p => p.ShopId == _shop && !p.IsSystem);
        var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == _shop);
        membership.ChangeAuthority(ShopRole.Owner, MembershipStatus.Suspended);
        await db.SaveChangesAsync();
        foreach (var url in new[] {
            "/api/customers/directory",
            "/api/suppliers/directory",
            $"/api/customers/{customer.Id}",
            $"/api/suppliers/{supplier.Id}" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task EmptyDirectory_ReturnsZeroSummary()
    {
        var customers = await Get("/api/customers/directory");
        var suppliers = await Get("/api/suppliers/directory?include_system=false");
        Assert.Empty(customers.GetProperty("items").EnumerateArray());
        Assert.Empty(suppliers.GetProperty("items").EnumerateArray());
        Assert.All(customers.GetProperty("summary").EnumerateObject(), p => Assert.Equal(0m, p.Value.GetDecimal()));
        Assert.All(suppliers.GetProperty("summary").EnumerateObject(), p => Assert.Equal(0m, p.Value.GetDecimal()));
    }

    [Fact]
    public async Task TenThousandParties_LateMatchCompleteCountGlobalSummary_ConstantCommands()
    {
        await using (var db = Owner())
        {
            var actor = await db.ShopMemberships.Where(m => m.ShopId == _shop).Select(m => m.UserId).FirstAsync();
            var customers = Enumerable.Range(
                0,
                10000).Select(
                    i => Customer.Create(
                        _shop,
                        $"Party {i:00000}",
                        $"{i:0000000000}",
                        i >= 9900 ? "Late target" : "Road",
                        i % 2 == 0,
                        5)).ToArray();
            var suppliers = Enumerable.Range(
                0,
                10000).Select(
                    i => Supplier.Create(
                        _shop,
                        $"Party {i:00000}",
                        i >= 9900 ? "Late target" : null,
                        $"{i:0000000000}",
                        new("Road", "City", null),
                        TestSupplierProfiles.Karnataka,
                        i % 2 == 0,
                        i % 3 == 0)).ToArray();
            db.AddRange(customers);
            db.AddRange(suppliers);
            foreach (var customer in customers)
            {
                SeedDirectoryLedger(db, actor, customer);
            }
            foreach (var supplier in suppliers)
            {
                db.Add(
                    SupplierLedgerEntry.Create(
                        _shop,
                        supplier.Id,
                        null,
                        SupplierLedgerEntryType.RecordAdjusted,
                        10,
                        new(2026, 6, 1),
                        null,
                        actor).Value);
                db.Add(
                    SupplierLedgerEntry.Create(
                        _shop,
                        supplier.Id,
                        null,
                        SupplierLedgerEntryType.PaymentMade,
                        supplier.IsActive ? 4 : 15,
                        new(2026, 6, 1),
                        null,
                        actor).Value);
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        foreach (var party in new[] { "customers", "suppliers" })
        {
            await VerifyLateDirectorySearchAsync(party);
        }
    }

    private void SeedDirectoryLedger(ApplicationDbContext db, Guid actor, Customer customer)
    {
        db.Add(
            CustomerLedgerEntry.Create(
                _shop,
                customer.Id,
                null,
                CustomerLedgerEntryType.ReturnCreditReversal,
                10,
                new(2026, 6, 1),
                null,
                actor).Value);
        db.Add(
            CustomerLedgerEntry.Create(
                _shop,
                customer.Id,
                null,
                CustomerLedgerEntryType.PaymentReceived,
                customer.IsActive ? 4 : 15,
                new(2026, 6, 1),
                null,
                actor).Value);
    }

    private async Task VerifyLateDirectorySearchAsync(string party)
    {
        using var memory = new ReadMemoryObservation();
        var before = GC.GetTotalAllocatedBytes();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var firstReads = ObserveRequest();
        var first = await Get($"/api/{party}/directory?include_system=false&pageSize=100");
        Assert.Equal(10000, first.GetProperty("totalCount").GetInt32());
        Assert.Equal(100, first.GetProperty("items").GetArrayLength());
        using var lastReads = ObserveRequest();
        var last = await Get($"/api/{party}/directory?include_system=false&pageSize=100&pageNumber=100");
        Assert.Equal(100, last.GetProperty("items").GetArrayLength());
        Assert.Equal("Party 09900", last.GetProperty("items")[0].GetProperty("name").GetString());
        using var lateReads = ObserveRequest();
        var late = await Get($"/api/{party}/directory?include_system=false&pageSize=10&search=Late%20target&status=active");
        Assert.Equal(50, late.GetProperty("totalCount").GetInt32());
        Assert.Equal(10, late.GetProperty("items").GetArrayLength());
        Assert.Equal(first.GetProperty("summary").GetRawText(), late.GetProperty("summary").GetRawText());
        var summary = first.GetProperty("summary");
        if (party == "customers")
        {
            Assert.Equal(10000, summary.GetProperty("totalCustomers").GetInt32());
            Assert.Equal(30000m, summary.GetProperty("outstandingBalance").GetDecimal());
            Assert.Equal(5000, summary.GetProperty("outstandingCount").GetInt32());
            Assert.Equal(50000m, summary.GetProperty("totalCreditIssued").GetDecimal());
            Assert.Equal(10000, summary.GetProperty("accountsWithCredit").GetInt32());
            Assert.Equal(0m, summary.GetProperty("monthlyRevenue").GetDecimal());
        }
        else
        {
            Assert.Equal(10000, summary.GetProperty("totalSuppliers").GetInt32());
            Assert.Equal(5000, summary.GetProperty("activeSuppliers").GetInt32());
            Assert.Equal(3334, summary.GetProperty("preferredSuppliers").GetInt32());
            Assert.Equal(30000m, summary.GetProperty("pendingPayables").GetDecimal());
        }
        Assert.NotEmpty(firstReads.Reads);
        Assert.Equal(firstReads.Reads.Count, lastReads.Reads.Count);
        Assert.Equal(firstReads.Reads.Count, lateReads.Reads.Count);
        Assert.Equal(party == "customers" ? 9 : 5, firstReads.Reads.Count);
        foreach (var observation in new[] { firstReads, lastReads, lateReads })
        {
            Assert.All(observation.Reads, read => Assert.InRange(read.Rows, 0, 100));
            Assert.All(
                observation.Reads.Where(read => read.Sql.Contains("ledger_entries", StringComparison.Ordinal)),
                read => Assert.True(read.IsAggregate, "Ledger histories must remain SQL aggregates."));
        }
        output.WriteLine(
            $"directory {party} parties=10000 ledgerRows=20000 commands/page={firstReads.Reads.Count} " +
            $"firstRows={firstReads.Reads.Sum(r => r.Rows)} lastRows={lastReads.Reads.Sum(r => r.Rows)} " +
            $"filteredRows={lateReads.Reads.Sum(r => r.Rows)} " +
            $"maxReaderRows={firstReads.Reads.Max(r => r.Rows)} threeRequestsMs={watch.ElapsedMilliseconds} " +
            $"allocatedBytes={GC.GetTotalAllocatedBytes() - before} " +
            $"sampledPeakManagedBytes={memory.PeakManagedBytes} " +
            $"sampledPeakResidentBytes={memory.PeakResidentBytes}");
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(2001, "pdf", "lineItems", "Export.PdfRowLimitExceeded")]
    [InlineData(50000, "xlsx", "summary", "Export.ReadLimitExceeded")]
    public async Task OversizedExport_NoDetailReader(int lines, string format, string level, string code)
#pragma warning restore CA1506
    {
        await using (var db = Owner())
        {
            var actor = await db.ShopMemberships.Where(m => m.ShopId == _shop).Select(m => m.UserId).FirstAsync();
            var service = Service.Create(_shop, "BUDGET", "Service", null, 1, null, 0, false, true, actor);
            var line = SaleItem.CreateService(_shop, service.Id, "Service", "BUDGET", 1, 0, 1, 1, 0, false, false);
            var sale = TestSales.Create(
                _shop,
                "OVERSIZED",
                null,
                "Buyer",
                null,
                PaymentMethod.Cash,
                new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero),
                lines,
                0,
                lines,
                0,
                [line]);
            db.AddRange(service, sale);
            await db.SaveChangesAsync();
            // Avoid evaluating jsonb_populate_record separately for every sale_items column.
            await db.Database.ExecuteSqlAsync($"""
                WITH copies AS MATERIALIZED (
                    SELECT jsonb_populate_record(NULL::sale_items,
                        to_jsonb(source) || jsonb_build_object('id', gen_random_uuid())) AS line
                    FROM sale_items source CROSS JOIN generate_series(1, {lines - 1}) WHERE source.sale_id = {sale.Id}
                )
                INSERT INTO sale_items SELECT (line).* FROM copies
                """);
        }
        using var observed = ObserveRequest();
        var response = await _client.GetAsync($"/api/exports/sales?format={format}&level={level}&startDate=2026-06-01&endDate=2026-06-30");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.NotEmpty(observed.Reads);
        Assert.All(observed.Reads, read => { Assert.True(read.IsAggregate, read.Sql); Assert.InRange(read.Rows, 0, 1); });
    }

    private ReadQueryProbe.Observation ObserveRequest()
    {
        var observed = _probe.Observe();
        _client.DefaultRequestHeaders.Remove(ReadQueryProbe.Header);
        _client.DefaultRequestHeaders.Add(ReadQueryProbe.Header, observed.Id);
        return observed;
    }

    [Fact]
    public async Task SupplierPage_ConstantQueryCount()
    {
        await Seed(1);
        _commands.Sql.Clear();
        await Get("/api/suppliers/directory?include_system=false&pageSize=100");
        var one = _commands.Sql.Count;
        await Seed(99);
        _commands.Sql.Clear();
        await Get("/api/suppliers/directory?include_system=false&pageSize=100");
        Assert.Equal(one, _commands.Sql.Count);
        Assert.InRange(one, 1, 16);
        Assert.Contains(_commands.Sql, sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(_commands.Sql, sql => sql.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase));
    }
}
