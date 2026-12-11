using BarcodeAPI.Domain.Entities;
using BarcodeAPI.Domain.Interfaces.Repositories;

namespace BarcodeAPI.Api.Tests;

internal sealed class FakeProductRepository : IProductRepository
{
    public Func<string, Product?>? OnGetByBarcode { get; set; }
    public Func<List<string>, List<Product>>? OnGetByBarcodes { get; set; }
    public Product? AddedProduct { get; private set; }
    public Exception? ThrowOnAdd { get; set; }

    public Task AddAsync(Product product, CancellationToken ct = default)
    {
        if (ThrowOnAdd is not null)
        {
            throw ThrowOnAdd;
        }

        AddedProduct = product;
        return Task.CompletedTask;
    }

    public Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken ct = default)
        => Task.FromResult(OnGetByBarcode?.Invoke(barcode));

    public Task<List<Product>> GetByBarcodesAsync(List<string> barcodes, CancellationToken ct = default)
        => Task.FromResult(OnGetByBarcodes?.Invoke(barcodes) ?? []);

    public Task<List<(string Barcode, string Name, string Reason)>> AddBatchAsync(
        List<Product> products,
        CancellationToken ct = default)
        => Task.FromResult<List<(string Barcode, string Name, string Reason)>>([]);
}
