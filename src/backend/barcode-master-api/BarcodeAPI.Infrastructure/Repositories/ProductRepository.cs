using BarcodeAPI.Domain.Entities;
using BarcodeAPI.Domain.Interfaces.Repositories;
using BarcodeAPI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BarcodeAPI.Infrastructure.Repositories;

public class ProductRepository(ApplicationDbContext context) : IProductRepository
{
    public async Task AddAsync(Product product, CancellationToken ct = default)
    {
        await context.Products.AddAsync(product, ct);
        await context.SaveChangesAsync(ct);
    }

    private static readonly Func<ApplicationDbContext, string, CancellationToken, Task<Product?>> Lookup =
        EF.CompileAsyncQuery((ApplicationDbContext db, string barcode, CancellationToken ct) =>
            db.Products.AsNoTracking().FirstOrDefault(product => product.Barcode == barcode));

    public Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken ct = default) => Lookup(context, barcode, ct);

#pragma warning disable CA1062 // An explicit null guard on barcodes would change exception behavior.
    public async Task<List<Product>> GetByBarcodesAsync(List<string> barcodes, CancellationToken ct = default)
    {
        if (barcodes.Count == 0)
        {
            return [];
        }

        return await context.Products.AsNoTracking().Where(product => barcodes.Contains(product.Barcode)).ToListAsync(ct);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on products would change exception behavior.
    public async Task<List<(string Barcode, string Name, string Reason)>> AddBatchAsync(
        List<Product> products, CancellationToken ct = default)
    {
        var failures = new List<(string Barcode, string Name, string Reason)>();

        if (products.Count == 0)
        {
            return failures;
        }

        var barcodes = products.Select(p => p.Barcode).ToList();
        var existingBarcodeSet = (await context.Products.AsNoTracking()
            .Where(product => barcodes.Contains(product.Barcode))
            .Select(product => product.Barcode)
            .ToListAsync(ct)).ToHashSet();

        var toInsert = new List<Product>(products.Count);
        foreach (var p in products)
        {
            if (existingBarcodeSet.Contains(p.Barcode))
            {
                failures.Add((p.Barcode, p.Name, "DUPLICATE: Barcode already exists"));
            }
            else
            {
                toInsert.Add(p);
            }
        }

        if (toInsert.Count == 0)
        {
            return failures;
        }

        try
        {
            var ids = toInsert.Select(p => p.Id).ToArray();
            var barcodeArray = toInsert.Select(p => p.Barcode).ToArray();
            var nameArray = toInsert.Select(p => p.Name).ToArray();
            var createdAts = toInsert.Select(p => p.CreatedAt).ToArray();

            // Raw SQL reason: Multi-array UNNEST preserves the single-statement, all-or-nothing batch insert without per-row round trips.
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO "Products" ("Id", "Barcode", "Name", "CreatedAt")
                SELECT * FROM UNNEST({ids}, {barcodeArray}, {nameArray}, {createdAts})
                """, ct);
        }
#pragma warning disable CA1031 // Preserve fallback behavior for unexpected provider failures.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // If entire batch insert blows up, mark all as failed (continues processing)
            foreach (var p in toInsert)
            {
                failures.Add((p.Barcode, p.Name, $"INSERT_ERROR: {ex.Message}"));
            }
        }

        return failures;
    }
#pragma warning restore CA1062
}
