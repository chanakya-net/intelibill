using System.Text.Json;
using BarcodeAPI.Application.Features.Products.Commands;
using BarcodeAPI.Domain.Interfaces.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace BarcodeAPI.Api.Tests;

public sealed class BarcodeHostTests
{
    [Fact]
    public async Task Host_DispatchesCreateProductCommand()
    {
        var repository = new FakeProductRepository();
        await using var baseFactory = new WebApplicationFactory<Program>();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IProductRepository>();
                services.AddSingleton<IProductRepository>(repository);
            });
        });
        using var scope = factory.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

        await bus.InvokeAsync(new CreateProductCommand("123", "Rice"));

        Assert.Equal("123", repository.AddedProduct?.Barcode);
        Assert.Equal("Rice", repository.AddedProduct?.Name);
    }

    [Fact]
    public async Task Development_OpenApiDescribesProductController()
    {
        await using var baseFactory = new WebApplicationFactory<Program>();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();

        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        Assert.Equal("3.2.0", document.RootElement.GetProperty("openapi").GetString());
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/products/{barcode}").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/products/lookup").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/products/batch").TryGetProperty("post", out _));
    }
}
