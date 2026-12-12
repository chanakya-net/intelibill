using System.Data.Common;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Events;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class SaveChangesAndCommitTests(PostgreSqlTestFixture fixture) : SalesControllerTestBase(fixture)
{
    [Fact]
    public async Task SaveChangesAndCommit_ScansOnceRestoresDetectionAndCommitsItemAndAuditBeforePublishing()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var shopId = await GetShopIdFromTokenAsync(client, token);
        var userId = OfflineIssuer.Of(token);
        await using var scope = _factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IWorkerSessionScope>().Enter(userId, shopId);
        var bus = new TestMessageContext();
        var probe = new CommitProbe(bus);
        await using var context = CreateSut(services, bus, probe);
        var unitOfWork = new UnitOfWork(context);
        var item = Item.Create(shopId, "Basmati Rice", null, "kg", UniqueBarcode(), true, userId, "1006", 5m);

        await unitOfWork.BeginTransactionAsync();
        context.Items.Add(item);
        var scans = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => scans++;
        await unitOfWork.SaveChangesAndCommitAsync();

        Assert.Equal(1, scans);
        Assert.True(probe.DetectionEnabledAtCommit);
        Assert.Equal(0, probe.MessagesAtCommit);
        var envelope = Assert.IsType<Envelope>(Assert.Single(bus.Published));
        var published = Assert.IsType<ItemCreatedDomainEvent>(envelope.Message);
        Assert.Equal(item.Id, published.ItemId);

        await using var readerScope = _factory.Services.CreateAsyncScope();
        var reader = readerScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saved = await reader.Items.SingleAsync(row => row.Id == item.Id);
        Assert.Equal(item.Name, saved.Name);
        var itemId = item.Id.ToString("D");
        var audit = await reader.AuditOutboxEntries.SingleAsync(row =>
            row.ShopId == shopId && row.Payload.Contains(itemId));
        Assert.Contains(AuditActions.ItemCreated, audit.Payload, StringComparison.Ordinal);
    }

    private ApplicationDbContext CreateSut(IServiceProvider services, TestMessageContext bus, CommitProbe probe)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_factory.RuntimeConnectionString)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(services.GetServices<IInterceptor>())
            .AddInterceptors(probe)
            .Options;
        return new ApplicationDbContext(
            options,
            services.GetRequiredService<ICurrentSessionContext>(),
            bus,
            services.GetRequiredService<AuditStagingBuffer>());
    }

    private sealed class CommitProbe(TestMessageContext bus) : DbTransactionInterceptor
    {
        public bool? DetectionEnabledAtCommit { get; private set; }
        public int? MessagesAtCommit { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            DetectionEnabledAtCommit = eventData.Context?.ChangeTracker.AutoDetectChangesEnabled;
            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            MessagesAtCommit = bus.Published.Count;
            return Task.CompletedTask;
        }
    }
}
