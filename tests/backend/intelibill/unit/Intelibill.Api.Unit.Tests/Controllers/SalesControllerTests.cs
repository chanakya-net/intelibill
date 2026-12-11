using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ErrorOr;
using System.Text;
using System.Text.Json;
using Intelibill.Api.Controllers;
using Intelibill.Shared.Web.Logging;
using Intelibill.Api.Unit.Tests.Logging;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Application.Features.OfflineSalesSnapshot.DTOs;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;
using Intelibill.Application.Features.Sales.Commands.ReserveInvoiceLease;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Commands.VoidSaleReturn;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Queries.SearchSellables;
using Intelibill.Application.Features.Sales.Queries.GetSaleByReturnNumber;
using Intelibill.Application.Features.Sales.Queries.GetSales;
using Intelibill.Application.Features.Sales.Queries.GetSaleDetail;
using Intelibill.Application.Features.Sales.Queries.PreviewSale;
using Intelibill.Application.Features.Sales.Queries.PreviewSaleReturn;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Serilog.Events;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Controllers;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class SalesControllerTests : IDisposable
#pragma warning restore CA1506
{
    private const string StreamSentinel = "Host=db;Password=snapshot-sentinel-3e1f";

    private readonly IMessageBus _bus = Substitute.For<IMessageBus>();
    private readonly IOfflineSalesSnapshotStreamingService _offlineSnapshotStreamingService =
        Substitute.For<IOfflineSalesSnapshotStreamingService>();
    private readonly IOfflineLicencePermitIssuer _permitIssuer = Substitute.For<IOfflineLicencePermitIssuer>();
    private readonly CapturedLog _log = new();
    private readonly SalesController _controller;

    public SalesControllerTests()
    {
        _controller = new SalesController(
            _bus,
            _offlineSnapshotStreamingService,
            new OfflineSnapshotPermitStreamer(_permitIssuer),
            new SafeDiagnosticWriter(_log.CreateLogger<SafeDiagnosticWriter>()));
    }

    public void Dispose() => _log.Dispose();

    [Fact]
    public async Task SnapshotFailure_AfterFirstRecord_EmitsSafeErrorWithoutComplete()
    {
        var (_, shopId) = ArrangeSnapshotCaller();
        _offlineSnapshotStreamingService
            .StreamAsync(shopId, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call => StreamThenFail(shopId, call.ArgAt<Guid>(1), recordsBeforeFailure: 1));

        await _controller.StreamOfflineSnapshot(cancellationToken: CancellationToken.None);

        var body = ReadBody();
        var lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("metadata", JsonElement.Parse(lines[0]).GetProperty("type").GetString());

        var record = JsonElement.Parse(lines[1]);
        Assert.Equal("error", record.GetProperty("type").GetString());
        var error = record.GetProperty("error");
        Assert.Equal("OfflineSnapshot.StreamFailed", error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        var traceId = error.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(traceId));

        Assert.DoesNotContain(
            lines,
            line => JsonElement.Parse(line).GetProperty("type").GetString() == "complete");
        Assert.DoesNotContain("snapshot-sentinel", body, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(InvalidOperationException), body, StringComparison.Ordinal);

        var diagnostic = Assert.Single(_log.Events, e => e.Level == LogEventLevel.Error);
        Assert.Equal(traceId, (diagnostic.Properties["TraceId"] as ScalarValue)?.Value);
        Assert.Equal("OfflineSnapshot.StreamFailed", (diagnostic.Properties["ErrorCode"] as ScalarValue)?.Value);
        Assert.DoesNotContain("snapshot-sentinel", _log.RenderedCompact(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SnapshotFailure_BeforeFirstRecord_LeavesResponseToSafeErrorHandler()
    {
        var (_, shopId) = ArrangeSnapshotCaller();
        _offlineSnapshotStreamingService
            .StreamAsync(shopId, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call => StreamThenFail(shopId, call.ArgAt<Guid>(1), recordsBeforeFailure: 0));

        // Nothing has been written, so the request can still be answered as an ordinary failure
        // by the exception middleware: a status the client checks, not a 200 with an error line.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _controller.StreamOfflineSnapshot(cancellationToken: CancellationToken.None));

        Assert.Equal(string.Empty, ReadBody());
        Assert.Empty(_log.Events);
    }

    [Fact]
    public async Task SnapshotDisconnect_IsNotRecordedAsAnIncident()
    {
        var (_, shopId) = ArrangeSnapshotCaller();
        using var disconnected = new CancellationTokenSource();
        _offlineSnapshotStreamingService
            .StreamAsync(shopId, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call => StreamThenDisconnect(shopId, call.ArgAt<Guid>(1), disconnected));

        // The caller is gone: nothing is written for them and the middleware's cancellation path
        // decides what is logged.
        await Assert.ThrowsAsync<IOException>(() => _controller.StreamOfflineSnapshot(cancellationToken: disconnected.Token));

        Assert.Empty(_log.Events);
        Assert.Single(ReadBody().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task StreamOfflineSnapshot_WhenBindingIsPartial_ReturnsBadRequest()
    {
        ArrangeSnapshotCaller();

        await _controller.StreamOfflineSnapshot(leaseId: Guid.NewGuid(), cancellationToken: CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, _controller.HttpContext.Response.StatusCode);
    }

    private static async IAsyncEnumerable<IOfflineSalesSnapshotStreamRecord> StreamThenDisconnect(
        Guid shopId,
        Guid snapshotId,
        CancellationTokenSource disconnected)
    {
        yield return new OfflineSalesSnapshotMetadataRecord(
            new OfflineSalesSnapshotMetadata(snapshotId, shopId, 1, DateTimeOffset.UtcNow));

        await disconnected.CancelAsync();
        throw new IOException("The client reset the request stream.");
    }

    private (Guid UserId, Guid ShopId) ArrangeSnapshotCaller()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));
        _controller.HttpContext.Response.Body = new MemoryStream();
        _offlineSnapshotStreamingService
            .ValidateAccessAsync(userId, shopId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Success>>(Result.Success));
        return (userId, shopId);
    }

    private string ReadBody()
    {
        var body = _controller.HttpContext.Response.Body;
        body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(body, Encoding.UTF8, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static async IAsyncEnumerable<IOfflineSalesSnapshotStreamRecord> StreamThenFail(
        Guid shopId,
        Guid snapshotId,
        int recordsBeforeFailure)
    {
        if (recordsBeforeFailure > 0)
        {
            yield return new OfflineSalesSnapshotMetadataRecord(
                new OfflineSalesSnapshotMetadata(snapshotId, shopId, 1, DateTimeOffset.UtcNow));
        }

        await Task.Yield();
        throw new InvalidOperationException($"connection failed: {StreamSentinel}");
    }

    private void SetUserClaims(params Claim[] claims)
    {
        var identity = claims.Length == 0
            ? new ClaimsIdentity()
            : new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal },
        };
    }

    private void SetScopedSession(Guid userId, Guid shopId, Guid sessionId) =>
        SetUserClaims(
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim("sid", sessionId.ToString()),
            new Claim("security_version", "1"),
            new Claim("scope_version", "2"),
            new Claim("active_shop_id", shopId.ToString()),
            new Claim("active_shop_role", "Owner"));

    private static RecordSaleRequest CreateRequest(
        Guid? inventoryBatchId = null,
        IReadOnlyList<CreditNoteRedemptionRequest>? creditNoteRedemptions = null,
        bool creditNoteCustomerMismatchConfirmed = false) =>
        new(
            null,
            "Ravi Kumar",
            "+919876543210",
            $"sale-{Guid.NewGuid():N}",
            PaymentMethod.Cash,
            500m,
            0m,
            [new RecordSaleItemRequest("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, inventoryBatchId ?? Guid.NewGuid())],
            CreditNoteRedemptions: creditNoteRedemptions ?? [],
            CreditNoteCustomerMismatchConfirmed: creditNoteCustomerMismatchConfirmed);

    private static OfflineSalesSyncRequest CreateOfflineSyncRequest(Guid? batchId = null) =>
        new(
            "device-1",
            [
                new OfflineSaleSyncRequest(
                    $"offline-{Guid.NewGuid():N}",
                    "INV-2025-26-000001",
                    DateTimeOffset.UtcNow,
                    null,
                    "Ravi Kumar",
                    "+919876543210",
                    PaymentMethod.Cash,
                    118m,
                    0m,
                    100m,
                    118m,
                    0m,
                    18m,
                    118m,
                    InstantDiscountType.None,
                    0m,
                    null,
                    null,
                    null,
                    null,
                    [
                        new OfflineSaleSyncLineRequest(
                            "BC-001",
                            "B-01",
                            "Rice",
                            1m,
                            80m,
                            100m,
                            120m,
                            18m,
                            false,
                            batchId ?? Guid.NewGuid(),
                            100m,
                            0m,
                            0m,
                            100m,
                            18m,
                            118m,
                            null,
                            null,
                            InstantDiscountType.None,
                            0m,
                            null)
                    ])
            ]);

    private static SaleDto CreateDto() =>
        new(
            Guid.NewGuid(),
            "INV-20260416-ABCD1234",
            null,
            "Ravi Kumar",
            "+919876543210",
            PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            500m,
            0m,
            500m,
            0m,
            500m,
            45m,
            0m,
            [],
            []);

    private static InvoiceLeaseDto CreateLeaseDto(Guid shopId, string deviceId) =>
        new(
            Guid.NewGuid(),
            shopId,
            deviceId,
            "2025-26",
            "INV-2025-26-",
            6,
            1,
            200,
            1,
            200,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddDays(7));

    private static IReadOnlyList<SellableDto> CreateSellables() =>
        [
            SellableDto.FromInventoryBatch(
                Guid.NewGuid(),
                "BC-001",
                "Rice",
                "B-01",
                5m,
                100m,
                120m,
                18m,
                false,
                false,
                null),
            SellableDto.FromService(
                Guid.NewGuid(),
                "SVC-001",
                "Consulting",
                "Advice",
                250m,
                "9988",
                18m,
                false)
        ];
}
