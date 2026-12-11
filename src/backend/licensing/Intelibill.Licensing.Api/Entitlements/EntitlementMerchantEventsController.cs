using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Wolverine;

namespace Intelibill.Licensing.Api.Entitlements;

/// <summary>
/// The merchant's signed entitlement events. Each is anonymous to the authorization pipeline: the bounded raw body is read
/// and its service assertion verified for the exact path before the body is decoded, so an unsigned or misdirected call is
/// refused with a bare 401 and nothing is dispatched.
/// </summary>
[AllowAnonymous]
public sealed class EntitlementMerchantEventsController(LicensingEntitlementTransport transport, IMessageBus bus) : ControllerBase
{
    [HttpPost(CoverageTransferApprovalsV1.ReceiptPath)]
    public Task<IResult> ReceiveTransferReceiptAsync() =>
        ReceiveAsync<TransferReceiptV1>(

            CoverageTransferApprovalsV1.ReceiptPath,
            (item, body, proof) => new RecordCoverageTransferReceiptCommand(item, body, proof));

    [HttpPost(CoverageTransfersV1.ConsentReceiptPath)]
    public Task<IResult> ReceiveTransferConsentAsync() =>
        ReceiveAsync<CoverageTransferShopConsentV1>(

            CoverageTransfersV1.ConsentReceiptPath,
            (item, body, proof) => new RecordCoverageTransferConsentCommand(item, body, proof));

    [HttpPost(CoverageReplacementExceptionsV1.ConsentReceiptPath)]
    public Task<IResult> ReceiveExceptionConsentAsync() =>
        ReceiveAsync<CoverageReplacementExceptionConsentV1>(

            CoverageReplacementExceptionsV1.ConsentReceiptPath,
            (item, body, proof) => new RecordCoverageExceptionConsentCommand(item, body, proof));

    [HttpPost(CoverageReplacementExceptionsV1.DecisionReceiptPath)]
    public Task<IResult> ReceiveExceptionReceiptAsync() =>
        ReceiveAsync<CoverageExceptionReceiptV1>(

            CoverageReplacementExceptionsV1.DecisionReceiptPath,
            (item, body, proof) => new RecordCoverageExceptionReceiptCommand(item, body, proof));

    [HttpPost(CoverageReplacementsV1.ReceiptPath)]
    public Task<IResult> ReceiveReplacementConsentAsync() =>
        ReceiveAsync<ReplacementConsentV1>(

            CoverageReplacementsV1.ReceiptPath,
            (item, body, proof) => new RecordReplacementConsentCommand(item, body, proof));

    [HttpPost(CoverageSlotsV1.ReceiptPath)]
    public Task<IResult> ReceiveSlotConsentAsync() =>
        ReceiveAsync<CoverageSlotConsentV1>(

            CoverageSlotsV1.ReceiptPath,
            (item, body, proof) => new RecordCoverageSlotConsentCommand(item, body, proof));

    [HttpPost(CapacityReservationV1.ReceiptPath)]
    public Task<IResult> ReceiveCapacityReceiptAsync() =>
        ReceiveAsync<CapacityReceiptV1>(

            CapacityReservationV1.ReceiptPath,
            (item, body, proof) => new RecordCapacityReceiptCommand(item, body, proof));

    [HttpPost(ReductionTransportV1.ReceiptPath)]
    public Task<IResult> ReceiveReductionReceiptAsync() =>
        ReceiveAsync<ReductionReceiptV1>(

            ReductionTransportV1.ReceiptPath,
            (item, body, proof) => new RecordReductionReceiptCommand(item, body, proof));

    [HttpPost(EntitlementSnapshotsV1.AcknowledgementPath)]
    public Task<IResult> ReceiveAcknowledgementAsync() =>
        ReceiveAsync<EntitlementAcknowledgementV1>(

            EntitlementSnapshotsV1.AcknowledgementPath,
            (item, body, proof) => new AcknowledgeEntitlementSnapshotCommand(item, body, proof));

    [HttpPost(EntitlementSnapshotsV1.ReconciliationPath)]
    public Task<IResult> ReceiveReconciliationAsync() =>
        ReceiveAsync<EntitlementReconciliationV1>(

            EntitlementSnapshotsV1.ReconciliationPath,
            (item, body, proof) => new ReconcileEntitlementSnapshotCommand(item, body, proof));

    [HttpPost(OfflineDeviceObservationsV1.Path)]
    public Task<IResult> ReceiveDeviceObservationAsync() =>
        ReceiveAsync<OfflineDeviceObservationV1>(

            OfflineDeviceObservationsV1.Path,
            (item, body, proof) => new RecordDeviceObservationCommand(item, body, proof));

    private async Task<IResult> ReceiveAsync<T>(

        string path,
        Func<T, byte[], VerifiedServiceAssertion, object> message)
        where T : class
    {
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, EntitlementSnapshotsV1.BodyLimit) is not { } request
            || transport.Verify(path, request.Token, request.Body) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var body = JsonSerializer.Deserialize<T>(request.Body, EntitlementSnapshotsV1.Json);
            if (body is null)
            {
                return Results.BadRequest();
            }

            var result = await bus.InvokeAsync<ErrorOr<Success>>(message(body, request.Body, proof), HttpContext.RequestAborted);
            return Answer(result);
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            return Results.StatusCode(503);
        }
    }

    private static IResult Answer(ErrorOr<Success> result)
    {
        if (!result.IsError)
        {
            return Results.NoContent();
        }

        return result.FirstError.Type switch
        {
            ErrorType.Validation => Results.BadRequest(),
            ErrorType.Unauthorized => Results.Unauthorized(),
            ErrorType.Conflict => Results.Conflict(),
            _ => Results.StatusCode(503),
        };
    }
}
