using Intelibill.Application.Features.Expiry;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.OfflineReconciliation.Commands.SubmitRecoveryBundle;
using Intelibill.Application.Features.OfflineReconciliation.DTOs;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.OfflineReconciliation;

public sealed partial class SubmitRecoveryBundleCommandHandlerTests
{
    [Fact]
    public async Task ServiceLineFields_ReadAsTheSyncEndpointMapsThem()
    {
        // The sync endpoint maps neither lineType nor serviceId, so recovery must not honour them either.
        var json = JsonSerializer.Serialize(new[] { Invoice(issuedBy: _staff.Id) }, WebOptions)
            .Replace("\"lineType\":\"Goods\"", "\"lineType\":\"Service\"", StringComparison.Ordinal)
            .Replace("\"serviceId\":null", $"\"serviceId\":\"{Guid.NewGuid()}\"", StringComparison.Ordinal);
        Assert.Contains("\"lineType\":\"Service\"", json, StringComparison.Ordinal);

        var result = await Handle(CommandFromText(json));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        var stored = OfflineSubmissionPayload.Deserialize(Assert.Single(_envelopes).PayloadJson)!;
        var line = Assert.Single(stored.Items);
        Assert.Equal("Goods", line.LineType);
        Assert.Null(line.ServiceId);
        _poster.Received().CheckStructure(
            Arg.Is<OfflineSaleSyncCommand>(s => s.Items.All(l => l.LineType == "Goods" && l.ServiceId == null)));
    }

    [Fact]
    public async Task SameBundle_HashesAlike_WhateverChecksumCase()
    {
        var command = Command([Invoice(issuedBy: _staff.Id)]);
        var hashes = new List<string>();
        _executor
            .When(e => e.ExecuteAsync(
                Arg.Any<FinancialOperationScope>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<ErrorOr<RecoverySubmissionResultDto>>>>(),
                Arg.Any<CancellationToken>()))
            .Do(call => hashes.Add(call.ArgAt<string>(3)));

        await Handle(command);
        await Handle(
            command with
            {
                Bundle = command.Bundle with
                {
                    Checksum = command.Bundle.Checksum.ToUpperInvariant(),
                    DeviceId = $" {DeviceId} "
                }
            });
        var other = Command([Invoice(clientSaleId: "client-2", issuedBy: _staff.Id)]);
        await Handle(other);

        Assert.Equal(3, hashes.Count);
        Assert.Equal(hashes[0], hashes[1]);
        Assert.NotEqual(hashes[0], hashes[2]);
    }

    [Fact]
    public async Task IdenticalSaleExists_LinksAlreadyPosted()
    {
        var invoice = Invoice(issuedBy: _staff.Id);
        var sale = SaleFor(OfflineSaleSyncIdempotencyHasher.ComputeHash(_shop.Id, DeviceId, invoice));
        _saleRepository.GetByClientSaleIdAsync(_shop.Id, DeviceId, "client-1", Arg.Any<CancellationToken>()).Returns(sale);

        var result = await Handle(Command([invoice]));

        var row = Assert.Single(result.Value.Results);
        Assert.Equal(RecoveryInvoiceStatus.AlreadyPosted, row.Status);
        Assert.Equal(sale.Id, row.SaleId);
        Assert.Null(row.CaseId);
        Assert.Empty(row.Errors);
        Assert.Equal(sale.Id, Assert.Single(_envelopes).SaleId);
        Assert.Empty(_issues);
        await AssertNoSaleStagedAsync();
    }

    [Fact]
    public async Task IdenticalSaleExists_UnattributableInvoice_StillLinksAlreadyPosted()
    {
        var invoice = Invoice(issuedBy: null);
        var sale = SaleFor(OfflineSaleSyncIdempotencyHasher.ComputeHash(_shop.Id, DeviceId, invoice));
        _saleRepository.GetByClientSaleIdAsync(_shop.Id, DeviceId, "client-1", Arg.Any<CancellationToken>()).Returns(sale);

        var result = await Handle(Command([invoice]));

        Assert.Equal(RecoveryInvoiceStatus.AlreadyPosted, Assert.Single(result.Value.Results).Status);
        Assert.Empty(_issues);
        Assert.Empty(_events);
    }

    [Fact]
    public async Task ChangedPayloadForPostedSale_OpensIdempotencyConflict()
    {
        var sale = SaleFor("a-different-hash");
        _saleRepository.GetByClientSaleIdAsync(_shop.Id, DeviceId, "client-1", Arg.Any<CancellationToken>()).Returns(sale);

        var result = await Handle(Command([Invoice(issuedBy: _staff.Id)]));

        var row = Assert.Single(result.Value.Results);
        Assert.Equal(RecoveryInvoiceStatus.ReviewOpened, row.Status);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, Assert.Single(row.Errors).Code);
        var issue = Assert.Single(_issues);
        Assert.Equal(ReconciliationIssueType.ValidationConflict, issue.IssueType);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, issue.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        Assert.Equal(sale.Id, issue.SaleId);
        var envelope = Assert.Single(_envelopes);
        Assert.Equal(envelope.Id, issue.OfflineSubmissionId);
        Assert.Null(envelope.SaleId);
        await AssertNoSaleStagedAsync();
    }

    [Fact]
    public async Task ArithmeticMismatch_OpensArithmeticCase()
    {
        // Paid and due still add up to the total, so only the recomputation catches the inflated tax.
        var result = await Handle(Command([Invoice(issuedBy: _staff.Id, totalTax: 20m)]));

        var row = Assert.Single(result.Value.Results);
        Assert.Equal(RecoveryInvoiceStatus.ReviewOpened, row.Status);
        Assert.Equal(Errors.Sale.OfflineArithmeticMismatch.Code, Assert.Single(row.Errors).Code);
        var issue = Assert.Single(_issues);
        Assert.Equal(row.CaseId, issue.Id);
        Assert.Equal(ReconciliationIssueType.ArithmeticConflict, issue.IssueType);
        Assert.Equal(Errors.Sale.OfflineArithmeticMismatch.Code, issue.Code);
        Assert.StartsWith("Offline invoice arithmetic (v1) does not reconcile:", issue.Message, StringComparison.Ordinal);
        Assert.Contains("totalTaxAmount supplied 20.00 expected 18.00", issue.Message, StringComparison.Ordinal);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        Assert.Equal(Assert.Single(_envelopes).Id, issue.OfflineSubmissionId);
        await AssertNoSaleStagedAsync();
    }

    [Fact]
    public async Task WebClientEnumNames_ReadAsTheSyncEndpointReadsThem()
    {
        // The web client's sync mapper sends the configured sale rule type by name and amounts as numbers.
        var json = JsonSerializer.Serialize(new[] { Invoice(issuedBy: _staff.Id) }, WebOptions)
            .Replace("\"paymentMethod\":1", "\"paymentMethod\":\"Cash\"", StringComparison.Ordinal)
            .Replace("\"configuredSaleRuleType\":null", "\"configuredSaleRuleType\":\"SalePercentage\"", StringComparison.Ordinal);
        Assert.Contains("\"SalePercentage\"", json, StringComparison.Ordinal);

        var result = await Handle(CommandFromText(json));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.NotEqual(RecoveryInvoiceStatus.Rejected, Assert.Single(result.Value.Results).Status);
        var stored = OfflineSubmissionPayload.Deserialize(Assert.Single(_envelopes).PayloadJson)!;
        Assert.Equal(PaymentMethod.Cash, stored.PaymentMethod);
        Assert.Equal(DiscountRuleType.SalePercentage, stored.ConfiguredSaleRuleType);
    }

    private void AssertEscalatedCase(RecoveryInvoiceResultDto row, OfflineSubmission envelope, Error reason)
    {
        Assert.Equal(OfflineSubmissionSource.Recovery, envelope.Source);
        Assert.Equal(_owner.Id, envelope.SubmittedByUserId);
        Assert.Equal(OperationId, envelope.RecoveryOperationId);
        var issue = Assert.Single(_issues);
        Assert.Equal(row.CaseId, issue.Id);
        Assert.Equal(ReconciliationIssueType.ProvenanceReview, issue.IssueType);
        Assert.Equal(reason.Code, issue.Code);
        Assert.Equal(ReconciliationCaseStatus.Escalated, issue.Status);
        Assert.Equal(envelope.Id, issue.OfflineSubmissionId);
        var escalation = Assert.Single(_events);
        Assert.Equal(issue.Id, escalation.CaseId);
        Assert.Equal(ReconciliationAction.Escalate, escalation.Action);
        Assert.Equal(ReconciliationCaseStatus.Open, escalation.FromStatus);
        Assert.Equal(ReconciliationCaseStatus.Escalated, escalation.ToStatus);
        Assert.Equal(_owner.Id, escalation.ActorUserId);
        Assert.Equal(reason.Description, escalation.Reason);
        Assert.Equal(OperationId, escalation.OperationKey);
    }

    private async Task AssertNoSaleStagedAsync()
    {
        await _poster.DidNotReceive().StageAsync(Arg.Any<OfflineSalePostingRequest>(), Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    private async Task AssertNothingWrittenAsync()
    {
        await _executor.DidNotReceive().ExecuteAsync(
            Arg.Any<FinancialOperationScope>(),
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<ErrorOr<RecoverySubmissionResultDto>>>>(),
            Arg.Any<CancellationToken>());
        Assert.Empty(_envelopes);
        Assert.Empty(_issues);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private SubmitRecoveryBundleCommand Command(IReadOnlyList<OfflineSaleSyncCommand> invoices, string operationId = OperationId) =>
        CommandFromText(JsonSerializer.Serialize(invoices, WebOptions), operationId);

    private SubmitRecoveryBundleCommand CommandFromText(string invoicesJson, string operationId = OperationId) =>
        new(
            _owner.Id,
            _shop.Id,
            operationId,
            new RecoveryBundle(
                SubmitRecoveryBundleCommandHandler.BundleFormat,
                SubmitRecoveryBundleCommandHandler.BundleVersion,
                _shop.Id,
                DeviceId,
                Now.AddHours(-1),
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invoicesJson))),
                invoicesJson));

    private OfflineSaleSyncCommand Invoice(
        string clientSaleId = "client-1",
        string invoiceNumber = InvoiceNumber,
        Guid? issuedBy = null,
        decimal totalTax = 18m)
    {
        var total = 100m + totalTax;
        return new OfflineSaleSyncCommand(
            clientSaleId,
            invoiceNumber,
            Now.AddDays(-5),
            null,
            null,
            null,
            PaymentMethod.Cash,
            total,
            0m,
            100m,
            total,
            0m,
            totalTax,
            total,
            InstantDiscountType.None,
            0m,
            null,
            null,
            null,
            null,
            [new OfflineSaleSyncLineCommand(
                "BC-1",
                "B-1",
                "Rice",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                _batchId,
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
                null)],
            CalculationVersion: 1,
            IssuedByUserId: issuedBy);
    }

    private OfflineSubmission StoreSyncEnvelope(OfflineSaleSyncCommand invoice, DateTimeOffset receivedAt)
    {
        var envelope = OfflineSubmission.Record(
            _shop.Id,
            DeviceId,
            invoice.ClientSaleId,
            invoice.InvoiceNumber,
            OfflineSaleSyncIdempotencyHasher.ComputeHash(_shop.Id, DeviceId, invoice),
            OfflineSubmissionPayload.Serialize(invoice),
            invoice.SoldAt,
            receivedAt,
            OfflineSubmissionSource.Sync,
            _staff.Id,
            invoice.IssuedByUserId,
            invoice.IssuedByUserId,
            _lease.Id,
            recoveryOperationId: null);
        _envelopes.Add(envelope);
        return envelope;
    }

    private ReconciliationIssue HeldCase(OfflineSubmission envelope, ReconciliationIssueType type, Error reason)
    {
        var issue = ReconciliationIssue.Create(
            _shop.Id,
            null,
            envelope.ClientSaleId,
            DeviceId,
            type,
            reason.Code,
            reason.Description,
            _staff.Id,
            invoiceNumber: envelope.InvoiceNumber,
            offlineSubmissionId: envelope.Id);
        _issues.Add(issue);
        return issue;
    }

    private Sale SaleFor(string requestHash) =>
        Sale.Create(
            _shop.Id,
            _staff.Id,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(DeviceId, "client-1"),
            requestHash,
            InvoiceNumber,
            null,
            null,
            null,
            PaymentMethod.Cash,
            Now.AddDays(-5),
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(Now.AddDays(-5)),
            118m,
            0m,
            118m,
            18m,
            [SaleItem.CreateGoods(
                _shop.Id,
                Guid.NewGuid(),
                _batchId,
                lineName: "Rice",
                lineCode: "BC-1",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                false)],
            source: SaleSource.Offline,
            clientSaleId: "client-1",
            deviceId: DeviceId,
            syncedAt: Now.AddDays(-1));

    private Task<ErrorOr<RecoverySubmissionResultDto>> Handle(SubmitRecoveryBundleCommand command) =>
        new SubmitRecoveryBundleCommandHandler(
            new RecoveryOperatorAuthorizer(_userRepository),
            new RecoveryInvoiceReceiver(_poster, _leaseRepository, _shopRepository, _submissionRepository),
            _submissionRepository,
            _saleRepository,
            _issueRepository,
            _eventRepository,
            new OfflineSaleVarianceAnalyzer(_issueRepository),
            _unitOfWork,
            _executor,
            new FixedClock(Now), ExpiryAuthority()).HandleAsync(command, CancellationToken.None);

    private static IOfflineExpiryAuthority ExpiryAuthority()
    {
        var authority = Substitute.For<IOfflineExpiryAuthority>();
        authority.ValidateFrozenAsync(
            Arg.Any<Guid>(),
            Arg.Any<OfflineSaleSyncCommand>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<IReadOnlyList<SaleExpiryDecision>>>(Array.Empty<SaleExpiryDecision>()));
        return authority;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
