using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

public sealed class TenantFileStoreAndWorkerSessionTests : IDisposable
{
    private static readonly Guid ShopA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ShopB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid UserA = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid UserB = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"ib-storage-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFilesystemStore_RoundTripsWriteOpenWriteAndDelete()
    {
        var store = new LocalFilesystemTenantFileStore(_tempRoot);
        var jobId = Guid.NewGuid();
        var key = TenantFileKeys.ExportJob(ShopA, jobId);
        var payload = Encoding.UTF8.GetBytes("hello-export-stream");

        await using (var input = new MemoryStream(payload))
        {
            await store.WriteAsync(ShopA, key, input, "text/plain");
        }

        await using (var read = await store.OpenReadAsync(ShopA, key))
        {
            Assert.NotNull(read);
            Assert.Equal("text/plain", read.ContentType);
            Assert.Equal(payload.Length, read.SizeBytes);
            using var copy = new MemoryStream();
            await read.Content.CopyToAsync(copy);
            Assert.Equal(payload, copy.ToArray());
        }

        var streamedKey = TenantFileKeys.TallyBatch(ShopA, Guid.NewGuid());
        var secondPayload = Encoding.UTF8.GetBytes("atomic-open-write");
        await using (var writer = await store.OpenWriteAsync(ShopA, streamedKey, "application/gzip"))
        {
            await writer.WriteAsync(secondPayload);
        }

        await using (var read2 = await store.OpenReadAsync(ShopA, streamedKey))
        {
            Assert.NotNull(read2);
            Assert.Equal("application/gzip", read2.ContentType);
            Assert.Equal(secondPayload.Length, read2.SizeBytes);
        }

        await store.DeleteAsync(ShopA, key);
        Assert.Null(await store.OpenReadAsync(ShopA, key));
        await store.DeleteAsync(ShopA, key); // idempotent
    }

    [Fact]
    public async Task LocalFilesystemStore_RejectsCrossShopAndTraversalKeys()
    {
        var store = new LocalFilesystemTenantFileStore(_tempRoot);
        var shopAKey = TenantFileKeys.ExportJob(ShopA, Guid.NewGuid());

        await Assert.ThrowsAsync<ArgumentException>(() => store.OpenReadAsync(ShopB, shopAKey));
        await Assert.ThrowsAsync<ArgumentException>(() => store.DeleteAsync(ShopB, shopAKey));
        await Assert.ThrowsAsync<ArgumentException>(() => store.OpenReadAsync(ShopA, "exports/../escape/1234"));
    }

    [Fact]
    public void OptionsValidation_EnforcesDefaultsAndAzureHttpsConstraint()
    {
        var defaultStorage = new FileStorageOptions();
        var defaultJobs = new ExportJobOptions();
        Assert.Equal(168, defaultStorage.ExportRetentionHours);
        Assert.Equal(1, defaultJobs.MaxConcurrentJobs);

        var validator = new FileStorageOptionsValidator();
        Assert.True(validator.Validate(null, defaultStorage).Succeeded);

        var validAzure = new FileStorageOptions
        {
            Provider = FileStorageOptions.AzureBlobProvider,
            BlobServiceUri = "https://intelibilldevfiles.blob.core.windows.net",
            ContainerName = "tenant-files",
        };
        Assert.True(validator.Validate(null, validAzure).Succeeded);

        var httpAzure = new FileStorageOptions
        {
            Provider = FileStorageOptions.AzureBlobProvider,
            BlobServiceUri = "http://insecure.blob.core.windows.net",
            ContainerName = "tenant-files",
        };
        Assert.True(validator.Validate(null, httpAzure).Failed);

        var badProvider = new FileStorageOptions { Provider = "S3" };
        Assert.True(validator.Validate(null, badProvider).Failed);
    }

    [Theory]
    [InlineData(192, true)]
    [InlineData(193, false)]
    [InlineData(720, false)]
    public void OptionsValidation_KeepsExportRetentionWithinTheEightDayBlobLifecycle(int hours, bool valid)
    {
        var validator = new FileStorageOptionsValidator();
        var options = new FileStorageOptions { ExportRetentionHours = hours };

        Assert.Equal(valid, validator.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void OptionsValidation_RefusesConnectionStringAndAutoCreateContainerOutsideDevAndTesting(
        string environmentName)
    {
        var validator = new FileStorageOptionsValidator(new FakeHostEnvironment(environmentName));
        var withConnectionString = new FileStorageOptions
        {
            Provider = FileStorageOptions.AzureBlobProvider,
            ConnectionString = "UseDevelopmentStorage=true",
            ContainerName = "tenant-files",
        };
        var withAutoCreate = new FileStorageOptions
        {
            Provider = FileStorageOptions.AzureBlobProvider,
            BlobServiceUri = "https://intelibillprodfiles.blob.core.windows.net",
            CreateContainerIfNotExists = true,
            ContainerName = "tenant-files",
        };

        var connResult = validator.Validate(null, withConnectionString);
        Assert.True(connResult.Failed);
        Assert.Contains(connResult.Failures!, failure => failure.Contains("ConnectionString", StringComparison.Ordinal));

        var autoCreateResult = validator.Validate(null, withAutoCreate);
        Assert.True(autoCreateResult.Failed);
        Assert.Contains(
            autoCreateResult.Failures!,
            failure => failure.Contains("CreateContainerIfNotExists", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void OptionsValidation_AllowsAzuriteOptionsInDevAndTestingAndStillRequiresUriWithoutConnectionString(
        string environmentName)
    {
        var validator = new FileStorageOptionsValidator(new FakeHostEnvironment(environmentName));
        var azurite = new FileStorageOptions
        {
            Provider = FileStorageOptions.AzureBlobProvider,
            ConnectionString = "UseDevelopmentStorage=true",
            CreateContainerIfNotExists = true,
            ContainerName = "tenant-files",
        };
        Assert.True(validator.Validate(null, azurite).Succeeded);

        var missingBoth = new FileStorageOptions
        {
            Provider = FileStorageOptions.AzureBlobProvider,
            ContainerName = "tenant-files",
        };
        var missingResult = validator.Validate(null, missingBoth);
        Assert.True(missingResult.Failed);
        Assert.Contains(
            missingResult.Failures!,
            failure => failure.Contains("BlobServiceUri", StringComparison.Ordinal));
    }

    [Fact]
    public void WorkerSessionScope_IsSingleUseAndRefusesActiveHttpContext()
    {
        var accessor = new HttpContextAccessor { HttpContext = null };
        var scope = new WorkerSessionScope(accessor);
        Assert.False(scope.IsEntered);
        Assert.Null(scope.UserId);
        Assert.Null(scope.ActiveShopId);

        scope.Enter(UserA, ShopA);
        Assert.True(scope.IsEntered);
        Assert.Equal(UserA, scope.UserId);
        Assert.Equal(ShopA, scope.ActiveShopId);

        Assert.Throws<InvalidOperationException>(() => scope.Enter(UserB, ShopB));

        accessor.HttpContext = new DefaultHttpContext();
        var httpScope = new WorkerSessionScope(accessor);
        Assert.Throws<InvalidOperationException>(() => httpScope.Enter(UserA, ShopA));
    }

    [Fact]
    public void CompositeSessionContext_PrefersHttpAndFallsBackToWorkerScope()
    {
        var accessor = new HttpContextAccessor { HttpContext = null };
        var httpSession = new HttpCurrentSessionContext(accessor);
        var workerScope = new WorkerSessionScope(accessor);
        var composite = new CompositeCurrentSessionContext(httpSession, workerScope, accessor);

        Assert.Null(composite.UserId);
        Assert.Null(composite.ActiveShopId);

        workerScope.Enter(UserA, ShopA);
        Assert.Equal(UserA, composite.UserId);
        Assert.Equal(ShopA, composite.ActiveShopId);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, UserB.ToString("D")),
            new Claim("active_shop_id", ShopB.ToString("D")),
        };
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
        };

        Assert.Equal(UserB, composite.UserId);
        Assert.Equal(ShopB, composite.ActiveShopId);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task TempArtifactWriter_StreamsHashesUploadsAndCleansUpTempFile()
#pragma warning restore CA1506
    {
        var storageRoot = Path.Combine(_tempRoot, "store");
        var stagingRoot = Path.Combine(_tempRoot, "staging");
        var store = new LocalFilesystemTenantFileStore(storageRoot);
        var options = Microsoft.Extensions.Options.Options.Create(new FileStorageOptions
        {
            LocalRootPath = storageRoot,
            TempDirectory = stagingRoot,
            ExportRetentionHours = 168,
        });

        var payload = Encoding.UTF8.GetBytes("{\"gstin\":\"27ABCDE1234F1Z5\"}");
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(payload));

        var producer = Substitute.For<IExportStreamingProducer>();
        producer.Kind.Returns(ExportJobKind.Gstr1);
        producer.ProduceAsync(
                Arg.Any<ExportJobExecutionContext>(),
                Arg.Any<Stream>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var destination = call.ArgAt<Stream>(1);
                await destination.WriteAsync(payload);
                return (ErrorOr<ExportJobProducedArtifact>)new ExportJobProducedArtifact(
                    "GSTR1.json",
                    "application/json",
                    """{"gstFiguresHash":"abc123"}""");
            });

        // The default lease renews every 100 seconds, so this quick run never reaches the database.
        var leaseKeeper = new ExportJobLeaseKeeper(
            Substitute.For<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new ExportJobOptions()),
            TimeProvider.System,
            NullLogger<ExportJobLeaseKeeper>.Instance);
        var writer = new ExportJobTempArtifactWriter([producer], store, options, leaseKeeper);
        var jobId = Guid.NewGuid();
        var lease = new ExportJobLease(ShopA, jobId, 1);
        var context = new ExportJobExecutionContext(
            jobId,
            ShopA,
            UserA,
            ExportJobKind.Gstr1,
            """{"returnType":"gstr1","period":"2026-04"}""",
            DateTimeOffset.UtcNow);

        var result = await writer.ProduceAndUploadAsync(context, lease, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(payload.Length, result.Value.SizeBytes);
        Assert.Equal(expectedSha, result.Value.ContentSha256);
        Assert.Empty(Directory.GetFiles(stagingRoot));

        await using var stored = await store.OpenReadAsync(ShopA, result.Value.StorageKey);
        Assert.NotNull(stored);
        using var copy = new MemoryStream();
        await stored.Content.CopyToAsync(copy);
        Assert.Equal(payload, copy.ToArray());

        // Unsupported kind fails cleanly without leaving temp files.
        var unsupported = await writer.ProduceAndUploadAsync(
            context with { Kind = ExportJobKind.ProfitLoss },
            lease,
            CancellationToken.None);
        Assert.True(unsupported.IsError);
        Assert.Equal(Errors.ExportJob.UnsupportedKind.Code, unsupported.FirstError.Code);
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Intelibill.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
