using System.Text;
using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Jobs.Commands.RequestExportJob;
using Intelibill.Application.Features.Exports.Jobs.Queries.DownloadExportJobFile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Exports.Jobs;

public sealed class ExportJobHandlersTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IExportJobRepository _jobRepository = Substitute.For<IExportJobRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IExportJobWakeupSignal _wakeupSignal = Substitute.For<IExportJobWakeupSignal>();
    private readonly IExportJobLimitPolicy _limitPolicy = Substitute.For<IExportJobLimitPolicy>();
    private readonly IAuditRecorder _auditRecorder = Substitute.For<IAuditRecorder>();
    private readonly ITenantFileStore _fileStore = Substitute.For<ITenantFileStore>();
    private readonly FixedTimeProvider _clock = new(Now);

    public ExportJobHandlersTests()
    {
        _shopRepository.GetActiveRoleAsync(UserId, ShopId, Arg.Any<CancellationToken>())
            .Returns(ShopRole.Owner);
        _limitPolicy.MaxActiveJobsPerShop.Returns(5);
    }

    [Theory]
    [InlineData(ExportJobKind.Sales, """{"format":"xlsx","level":"summary"}""")]
    [InlineData(ExportJobKind.Sales, """{"format":"pdf","level":"line-items","startDate":"2026-01-01","endDate":"2026-01-31"}""")]
    [InlineData(ExportJobKind.Sales, """{"format":"xlsx","level":"lineItems"}""")]
    [InlineData(ExportJobKind.ProfitLoss, """{"format":"xlsx","from":"2026-01-01","to":"2026-03-31","type":"sale"}""")]
    [InlineData(ExportJobKind.Tally, """{"from":"2026-04-01","to":"2026-04-30","scope":"All"}""")]
    [InlineData(ExportJobKind.TallyBatch, """{"from":"2026-04-01","to":"2026-04-30","scope":"Vouchers","mode":"OnlyNew"}""")]
    [InlineData(ExportJobKind.TallyOpeningBalances, """{"asOf":"2026-04-01"}""")]
    [InlineData(ExportJobKind.Gstr1, """{"returnType":"gstr1","period":"2026-04","format":"json"}""")]
    [InlineData(ExportJobKind.Gstr2b, """{"period":"2026-04","kind":"ims-advice","format":"xlsx"}""")]
    [InlineData(ExportJobKind.Gstr3b, """{"period":"2026-Q2","format":"pdf","view":"current"}""")]
    public void RequestValidator_AcceptsValidParametersForEveryKind(ExportJobKind kind, string json)
    {
        var validator = new RequestExportJobCommandValidator();
        var command = new RequestExportJobCommand(ShopId, UserId, "op-valid", kind, ParseJson(json));

        var result = validator.Validate(command);

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.ErrorMessage)));
    }

    [Theory]
    [InlineData(ExportJobKind.Sales, """{"format":"csv","level":"summary"}""", "Export.UnsupportedFormat")]
    [InlineData(
        ExportJobKind.Sales,
        """{"format":"xlsx","level":"summary","startDate":"2026-02-01","endDate":"2026-01-01"}""",
        "Export.InvalidDateRange")]
    [InlineData(
        ExportJobKind.Sales,
        """{"format":"xlsx","level":"summary","startDate":"2025-01-01","endDate":"2026-12-31"}""",
        "Export.DateRangeTooLong")]
    [InlineData(ExportJobKind.TallyBatch, """{"from":"2026-04-01","to":"2026-04-30","scope":"All"}""", "ExportJob.InvalidParameters")]
    [InlineData(ExportJobKind.TallyOpeningBalances, """{}""", "ExportJob.InvalidParameters")]
    [InlineData(ExportJobKind.Gstr1, """{"returnType":"gstr3b","period":"2026-04"}""", "ExportJob.InvalidParameters")]
    [InlineData(ExportJobKind.Gstr2b, """{"period":"2026-04","kind":"unknown"}""", "ExportJob.InvalidParameters")]
    [InlineData(ExportJobKind.Gstr3b, """{"period":"bad-period","format":"xlsx"}""", "ExportJob.InvalidParameters")]
    public void RequestValidator_RejectsInvalidParametersSynchronously(
        ExportJobKind kind,
        string json,
        string expectedCode)
    {
        var validator = new RequestExportJobCommandValidator();
        var command = new RequestExportJobCommand(ShopId, UserId, "op-invalid", kind, ParseJson(json));

        var result = validator.Validate(command);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, failure => failure.ErrorCode == expectedCode);
    }

    [Fact]
    public async Task RequestHandler_EnqueuesJobAndSignalsWakeup()
    {
        var sut = CreateRequestSut();
        var command = new RequestExportJobCommand(
            ShopId,
            UserId,
            "op-1",
            ExportJobKind.Sales,
            ParseJson("""{"level":"summary","format":"xlsx"}"""));

        var result = await sut.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(ExportJobState.Queued, result.Value.State);
        Assert.Equal("op-1", result.Value.OperationKey);
        await _jobRepository.Received(1).AddAsync(Arg.Any<ExportJob>(), Arg.Any<CancellationToken>());
        _auditRecorder.Received(1).Stage(Arg.Is<StagedAuditEvent>(e =>
            e.ShopId == ShopId
            && e.Action == AuditActions.ExportJobRequested
            && e.Category == AuditCategory.Fact
            && e.Entity.Type == "ExportJob"
            && e.Entity.Id == result.Value.Id.ToString("D")));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _wakeupSignal.Received(1).NotifyQueuedAsync(ShopId, result.Value.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RequestHandler_ReplaysIdempotentlyRegardlessOfJsonPropertyOrder()
    {
        var canonical = ExportJobParameterValidator.Canonicalize(
            ParseJson("""{"format":"xlsx","level":"summary"}"""));
        var existing = ExportJob.Queue(ShopId, ExportJobKind.Sales, "op-same", canonical, UserId, Now);
        _jobRepository.GetByOperationKeyAsync(ShopId, "op-same", Arg.Any<CancellationToken>())
            .Returns(existing);

        var sut = CreateRequestSut();
        var resend = new RequestExportJobCommand(
            ShopId,
            UserId,
            "op-same",
            ExportJobKind.Sales,
            ParseJson("""{"level":"summary","format":"xlsx"}"""));

        var result = await sut.HandleAsync(resend, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(existing.Id, result.Value.Id);
        await _jobRepository.DidNotReceive().AddAsync(Arg.Any<ExportJob>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RequestHandler_ReturnsConflictWhenOperationKeyReusedWithDifferentPayload()
    {
        var canonical = ExportJobParameterValidator.Canonicalize(
            ParseJson("""{"format":"xlsx","level":"summary"}"""));
        var existing = ExportJob.Queue(ShopId, ExportJobKind.Sales, "op-conflict", canonical, UserId, Now);
        _jobRepository.GetByOperationKeyAsync(ShopId, "op-conflict", Arg.Any<CancellationToken>())
            .Returns(existing);

        var sut = CreateRequestSut();
        var conflicting = new RequestExportJobCommand(
            ShopId,
            UserId,
            "op-conflict",
            ExportJobKind.Sales,
            ParseJson("""{"format":"pdf","level":"summary"}"""));

        var result = await sut.HandleAsync(conflicting, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.ExportJob.OperationKeyConflict.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task RequestHandler_EnforcesActiveJobCapAndRoleGuard()
    {
        _jobRepository.CountActiveForShopAsync(ShopId, Arg.Any<CancellationToken>()).Returns(5);
        var sut = CreateRequestSut();
        var cmd = new RequestExportJobCommand(
            ShopId,
            UserId,
            "op-cap",
            ExportJobKind.Sales,
            ParseJson("""{"format":"xlsx","level":"summary"}"""));

        var capped = await sut.HandleAsync(cmd, CancellationToken.None);
        Assert.True(capped.IsError);
        Assert.Equal("ExportJob.ActiveJobLimitReached", capped.FirstError.Code);

        _shopRepository.GetActiveRoleAsync(UserId, ShopId, Arg.Any<CancellationToken>())
            .Returns(ShopRole.Staff);
        var staffResult = await sut.HandleAsync(cmd, CancellationToken.None);
        Assert.True(staffResult.IsError);
        Assert.Equal(Errors.Export.UserIsNotOwnerOrManager.Code, staffResult.FirstError.Code);
    }

    [Fact]
    public async Task DownloadHandler_ReturnsExpectedErrorsAndMetadataHeaders()
    {
        var job = ExportJob.Queue(ShopId, ExportJobKind.Gstr1, "op-dl", "{}", UserId, Now);
        _jobRepository.GetByIdForShopAsync(ShopId, job.Id, Arg.Any<CancellationToken>()).Returns(job);
        var sut = CreateDownloadSut();

        var notReady = await sut.HandleAsync(new DownloadExportJobFileQuery(ShopId, UserId, job.Id), CancellationToken.None);
        Assert.Equal(Errors.ExportJob.NotReady.Code, notReady.FirstError.Code);

        job.TryClaim(Now, Now.AddMinutes(5), 2);
        var storageKey = TenantFileKeys.ExportJob(ShopId, job.Id);
        job.Complete(
            storageKey,
            "GSTR1.json",
            "application/json",
            4,
            new string('b', 64),
            """{"gstFiguresHash":"deadbeef","masterCount":3}""",
            Now,
            Now.AddHours(168));

        _fileStore.OpenReadAsync(ShopId, storageKey, Arg.Any<CancellationToken>())
            .Returns(new TenantFileReadResult(new MemoryStream(Encoding.UTF8.GetBytes("data")), "application/json", 4));

        var ok = await sut.HandleAsync(new DownloadExportJobFileQuery(ShopId, UserId, job.Id), CancellationToken.None);
        Assert.False(ok.IsError);
        Assert.Equal("deadbeef", ok.Value.ExtraHeaders["X-Gst-Figures-Hash"]);
        Assert.Equal("3", ok.Value.ExtraHeaders["X-Tally-Master-Count"]);
        await ok.Value.Content.DisposeAsync();

        _fileStore.OpenReadAsync(ShopId, storageKey, Arg.Any<CancellationToken>())
            .Returns((TenantFileReadResult?)null);
        var missing = await sut.HandleAsync(new DownloadExportJobFileQuery(ShopId, UserId, job.Id), CancellationToken.None);
        Assert.Equal(Errors.ExportJob.FileMissing.Code, missing.FirstError.Code);

        job.MarkExpired(Now.AddHours(169));
        var expired = await sut.HandleAsync(new DownloadExportJobFileQuery(ShopId, UserId, job.Id), CancellationToken.None);
        Assert.Equal(Errors.ExportJob.Expired.Code, expired.FirstError.Code);
    }

    private RequestExportJobCommandHandler CreateRequestSut() => new(
        _shopRepository,
        _jobRepository,
        _unitOfWork,
        _wakeupSignal,
        _limitPolicy,
        _auditRecorder,
        _clock);

    private DownloadExportJobFileQueryHandler CreateDownloadSut() => new(
        _shopRepository,
        _jobRepository,
        _fileStore,
        _clock);

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
