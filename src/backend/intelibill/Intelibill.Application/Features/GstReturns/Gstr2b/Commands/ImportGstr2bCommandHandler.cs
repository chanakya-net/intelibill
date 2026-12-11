using System.Security.Cryptography;
using System.Text;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;
using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Commands;

public sealed class ImportGstr2bCommandHandler(
    Gstr2bAccess access,
    Gstr2bWriteScope writeScope,
    IShopLicenceFence licence,
    IFinancialOperationExecutor executor,
    IGstReturnPeriodRepository returns,
    IGstr2bRepository repository,
    Gstr2bPeriodSynchronizer synchronizer,
    IUnitOfWork unitOfWork,
    IBusinessClock clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Gstr2bImportDto>> HandleAsync(ImportGstr2bCommand command, CancellationToken ct)
    {
        if (await writeScope.CheckActorAsync(command.Actor, ct) is { } denied)
        {
            return denied;
        }

        var key = Gstr2bWriteScope.OperationKey(command.OperationId);
        if (key.IsError)
        {
            return key.Errors;
        }

        if (!command.Period.IsValidGstPeriod || command.Period.Year >= 9999)
        {
            return Errors.GstReturn.PeriodInvalid;
        }

        var shop = await access.ReadShopAsync(command.Actor.ShopId, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var parsed = Gstr2bJsonParser.Parse(command.Json);
        if (parsed.IsError)
        {
            return parsed.Errors;
        }

        var valid = Gstr2bStatementValidator.Validate(parsed.Value, shop.Value.Gstin, command.Period);
        if (valid.IsError)
        {
            return valid.Errors;
        }

        var now = clock.UtcNow;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command.Json)));
        var intent = new ImportIntent(command, valid.Value, shop.Value, hash, now);
        ShopLicenceLease? lease = null;
        var scope = writeScope.Create(command.Actor, FinancialOperationType.Gstr2bImport, key.Value, shop.Value,
            () => lease is not { } activeLease ? null : writeScope.CheckSource(activeLease, shop.Value, command.Period, now));
        var payload = FinancialOperationHasher.Compute(new { command.Period, shop.Value.Gstin, Hash = hash });
        return await executor.ExecuteAsync(scope, command.Actor.UserId, shop.Value.ShopId, payload,
            token => ImportAsync(intent, active => lease = active, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Gstr2bImportDto>> ImportAsync(
        ImportIntent intent, Action<ShopLicenceLease> capture, CancellationToken ct)
    {
        var (command, _, shop, hash, now) = intent;
        var lease = await licence.EnterAsync(shop.ShopId, LicenceAction.SourceCorrection, ct);
        if (lease.IsError)
        {
            return lease.Errors;
        }

        capture(lease.Value);
        var filingKey = await access.FilingKeyAsync(shop, command.Period, ct);
        // The covering GSTR-3B row exists even for the first import and serializes writers and filing.
        var locked = await returns.LockForTransitionAsync(filingKey, ct);
        if (locked.Outcome != RowLockOutcome.Acquired || locked.Period is null)
        {
            return Errors.GstReturn.Busy;
        }

        if (locked.Period.Status == GstReturnStatus.Filed)
        {
            return Domain.Common.Errors.GstReturn.AlreadyFiled;
        }

        if (writeScope.CheckSource(lease.Value, shop, command.Period, now) is { } denial)
        {
            return denial;
        }

        var period = shop.Period(command.Period);
        var current = await repository.GetCurrentForUpdateAsync(period, ct);
        if (current?.ContentSha256 == hash)
        {
            return Gstr2bImportDto.From(current);
        }

        if (current is not null)
        {
            current.Supersede(now);
            // The partial unique current index requires releasing the previous row before inserting its successor.
            await unitOfWork.SaveChangesAsync(ct);
        }

        var (import, lines) = BuildImport(intent, period, current);
        repository.AddImport(import, lines);

        var matched = await synchronizer.SynchronizeAsync(import, lines, command.Actor.UserId, now, ct);
        if (matched.IsError)
        {
            return matched.Errors;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return Gstr2bImportDto.From(import);
    }

    private sealed record ImportIntent(
        ImportGstr2bCommand Command, Gstr2bStatement Statement, Gstr2bShop Shop, string Hash, DateTimeOffset Now);

    private static (Gstr2bImport Import, Gstr2bLine[] Lines) BuildImport(
        ImportIntent intent,
        Gstr2bPeriodKey period,
        Gstr2bImport? current)
    {
        var (command, statement, _, hash, now) = intent;
        var totals = Gstr2bEvidence.Sum(statement.Documents.Select(document =>
            Gstr2bEvidence.Signed(document.Amounts, document.DocumentKind == Gstr2bDocumentKind.CreditNote ? -1 : 1)));
        var import = Gstr2bImport.Create(
            period,
            (current?.ImportVersion ?? 0) + 1,
            (Gstr2bSourceFormat.Json, statement.SchemaVersion, statement.GeneratedOn),
            (hash, command.Json),
            (statement.Documents.Count, totals),
            (command.Actor.UserId, now));
        var lines = statement.Documents.Select(document => Gstr2bLine.Create(import, document)).ToArray();
        return (import, lines);
    }
}
