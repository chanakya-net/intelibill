using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Intelibill.Licensing.Api.Entitlements;

/// <summary>
/// The merchant's signed entitlement events. Each is anonymous to the authorization pipeline: the bounded raw body is read
/// and its service assertion verified for the exact path before the body is decoded, so an unsigned or misdirected call is
/// refused with a bare 401 and nothing is read from the database.
/// </summary>
[AllowAnonymous]
public sealed class EntitlementMerchantEventsController(LicensingEntitlementTransport transport, EntitlementMerchantEvents events)
    : ControllerBase
{
    [HttpPost(CoverageTransferApprovalsV1.ReceiptPath)]
    public Task<IResult> ReceiveTransferReceiptAsync() =>
        ReceiveAsync<TransferReceiptV1>(CoverageTransferApprovalsV1.ReceiptPath, events.TransferReceiptAsync);

    [HttpPost(CoverageTransfersV1.ConsentReceiptPath)]
    public Task<IResult> ReceiveTransferConsentAsync() =>
        ReceiveAsync<CoverageTransferShopConsentV1>(CoverageTransfersV1.ConsentReceiptPath, events.CoverageTransferConsentAsync);

    [HttpPost(CoverageReplacementExceptionsV1.ConsentReceiptPath)]
    public Task<IResult> ReceiveExceptionConsentAsync() =>
        ReceiveAsync<CoverageReplacementExceptionConsentV1>(
            CoverageReplacementExceptionsV1.ConsentReceiptPath,
            events.CoverageExceptionConsentAsync);

    [HttpPost(CoverageReplacementExceptionsV1.DecisionReceiptPath)]
    public Task<IResult> ReceiveExceptionReceiptAsync() =>
        ReceiveAsync<CoverageExceptionReceiptV1>(
            CoverageReplacementExceptionsV1.DecisionReceiptPath,
            events.CoverageExceptionReceiptAsync);

    [HttpPost(CoverageReplacementsV1.ReceiptPath)]
    public Task<IResult> ReceiveReplacementConsentAsync() =>
        ReceiveAsync<ReplacementConsentV1>(CoverageReplacementsV1.ReceiptPath, events.ReplacementConsentAsync);

    [HttpPost(CoverageSlotsV1.ReceiptPath)]
    public Task<IResult> ReceiveSlotConsentAsync() =>
        ReceiveAsync<CoverageSlotConsentV1>(CoverageSlotsV1.ReceiptPath, events.SlotConsentAsync);

    [HttpPost(CapacityReservationV1.ReceiptPath)]
    public Task<IResult> ReceiveCapacityReceiptAsync() =>
        ReceiveAsync<CapacityReceiptV1>(CapacityReservationV1.ReceiptPath, events.CapacityAsync);

    [HttpPost(ReductionTransportV1.ReceiptPath)]
    public Task<IResult> ReceiveReductionReceiptAsync() =>
        ReceiveAsync<ReductionReceiptV1>(ReductionTransportV1.ReceiptPath, events.ReductionAsync);

    [HttpPost(EntitlementSnapshotsV1.AcknowledgementPath)]
    public Task<IResult> ReceiveAcknowledgementAsync() =>
        ReceiveAsync<EntitlementAcknowledgementV1>(EntitlementSnapshotsV1.AcknowledgementPath, events.AcknowledgeAsync);

    [HttpPost(EntitlementSnapshotsV1.ReconciliationPath)]
    public Task<IResult> ReceiveReconciliationAsync() =>
        ReceiveAsync<EntitlementReconciliationV1>(EntitlementSnapshotsV1.ReconciliationPath, events.ReconcileAsync);

    [HttpPost(OfflineDeviceObservationsV1.Path)]
    public Task<IResult> ReceiveDeviceObservationAsync() =>
        ReceiveAsync<OfflineDeviceObservationV1>(OfflineDeviceObservationsV1.Path, events.ObserveDeviceAsync);

    private async Task<IResult> ReceiveAsync<T>(
        string path,
        Func<T, byte[], VerifiedServiceAssertion, CancellationToken, Task<ErrorOr<Success>>> process)
        where T : class
    {
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, EntitlementSnapshotsV1.BodyLimit) is not { } request
            || transport.Verify(path, request.Token, request.Body) is not { } proof)
            return Results.Unauthorized();
        try
        {
            var body = JsonSerializer.Deserialize<T>(request.Body, EntitlementSnapshotsV1.Json);
            if (body is null)
                return Results.BadRequest();
            var result = await process(body, request.Body, proof, HttpContext.RequestAborted);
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
            return Results.NoContent();
        return result.FirstError.Type switch
        {
            ErrorType.Validation => Results.BadRequest(),
            ErrorType.Unauthorized => Results.Unauthorized(),
            ErrorType.Conflict => Results.Conflict(),
            _ => Results.StatusCode(503),
        };
    }
}
