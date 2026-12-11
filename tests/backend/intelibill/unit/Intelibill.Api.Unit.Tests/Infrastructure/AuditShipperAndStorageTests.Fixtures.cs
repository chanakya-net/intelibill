using System.Diagnostics.Metrics;
using Azure;
using Azure.Data.Tables;
using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Audit;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

public sealed partial class AuditShipperAndStorageTests
{
    private static AuditOutboxItem CreateOutboxItem(long id, Guid shopId, DateTimeOffset occurredAt)
    {
        var eventId = Guid.CreateVersion7(occurredAt);
        var payload = $$"""{"v":1,"id":"{{eventId:D}}","shopId":"{{shopId:D}}","action":"ExportJob.Requested","category":"Fact"}""";
        return new AuditOutboxItem(id, eventId, shopId, occurredAt, payload);
    }

    private static MeterListener CreateMetricListener(
        Meter targetMeter,
        Action<string, long, ReadOnlySpan<KeyValuePair<string, object?>>> onLongMeasurement)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, targetMeter))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            onLongMeasurement(instrument.Name, measurement, tags));
        listener.Start();
        return listener;
    }

    private sealed class FakeAuditOutboxStore : IAuditOutboxStore
    {
        public Dictionary<Guid, IReadOnlyList<PendingAuditShop>> Pages { get; } = [];
        public Dictionary<Guid, IReadOnlyList<AuditOutboxItem>> Batches { get; } = [];
        public List<(Guid ShopId, long[] Ids)> Deleted { get; } = [];

        public Task<IReadOnlyList<PendingAuditShop>> ReadPendingShopPageAsync(
            Guid afterShopId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingAuditShop>>(
                Pages.TryGetValue(afterShopId, out var page) ? page : []);

        public Task<IReadOnlyList<AuditOutboxItem>> ReadBatchAsync(
            Guid shopId,
            int maxBatchEvents,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AuditOutboxItem>>(
                Batches.TryGetValue(shopId, out var batch) ? batch : []);

        public Task DeleteShippedAsync(
            Guid shopId,
            IReadOnlyCollection<long> ids,
            CancellationToken cancellationToken)
        {
            Deleted.Add((shopId, [.. ids]));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Intelibill.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
