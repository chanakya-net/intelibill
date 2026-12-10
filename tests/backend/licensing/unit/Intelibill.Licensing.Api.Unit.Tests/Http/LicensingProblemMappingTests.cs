using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.PublicErrors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Intelibill.Licensing.Api.Unit.Tests.Http;

/// <summary>
/// Catalogue errors reach the caller as the status their kind maps to, with the catalogue's code and message. The
/// provider console and the merchant-facing answers differ only where <see cref="LicensingProblems"/> says they do.
/// </summary>
public sealed class LicensingProblemMappingTests
{
    private static readonly Dictionary<string, Error> Catalogue = new()
    {
        ["Catalogue.DraftInvalid"] = Errors.Catalogue.DraftInvalid,
        ["Admin.SessionEnded"] = Errors.Admin.SessionEnded,
        ["Catalogue.AccessDenied"] = Errors.Catalogue.AccessDenied,
        ["Catalogue.DraftNotFound"] = Errors.Catalogue.DraftNotFound,
        ["Catalogue.DraftVersionConflict"] = Errors.Catalogue.DraftVersionConflict,
        ["Catalogue.Busy"] = Errors.Catalogue.Busy,
        ["Billing.CheckoutInvalid"] = Errors.Billing.CheckoutInvalid,
        ["Billing.DelegationInvalid"] = Errors.Billing.DelegationInvalid,
        ["Billing.AccountAccessDenied"] = Errors.Billing.AccountAccessDenied,
        ["Billing.CheckoutNotFound"] = Errors.Billing.CheckoutNotFound,
        ["Billing.CheckoutSourceChanged"] = Errors.Billing.CheckoutSourceChanged,
        ["Billing.DelegationUnavailable"] = Errors.Billing.DelegationUnavailable,
    };

    [Theory]
    [InlineData("Catalogue.DraftInvalid", 400)]
    [InlineData("Admin.SessionEnded", 401)]
    [InlineData("Catalogue.AccessDenied", 403)]
    [InlineData("Catalogue.DraftNotFound", 404)]
    [InlineData("Catalogue.DraftVersionConflict", 409)]
    [InlineData("Catalogue.Busy", 503)]
    public void A_console_refusal_answers_its_status_code_and_message(string code, int status)
    {
        var context = new DefaultHttpContext { TraceIdentifier = "console-trace" };
        var error = Catalogue[code];

        var result = Assert.IsType<JsonHttpResult<PublicError>>(LicensingProblems.Problem(context, error));

        Assert.Equal(status, result.StatusCode);
        Assert.Equal("application/problem+json", result.ContentType);
        Assert.Equal(new PublicError(status, code, error.Description, "console-trace"), result.Value);
    }

    [Theory]
    [InlineData("Billing.CheckoutInvalid", 400)]
    [InlineData("Billing.DelegationInvalid", 401)]
    [InlineData("Billing.AccountAccessDenied", 403)]
    [InlineData("Billing.CheckoutNotFound", 404)]
    [InlineData("Billing.CheckoutSourceChanged", 409)]
    [InlineData("Billing.DelegationUnavailable", 503)]
    public void A_merchant_facing_refusal_answers_its_status_code_and_message(string code, int status)
    {
        var context = new DefaultHttpContext { TraceIdentifier = "merchant-trace" };
        var error = Catalogue[code];

        var result = Assert.IsType<JsonHttpResult<PublicError>>(LicensingProblems.MerchantFailure(context, error));

        Assert.Equal(status, result.StatusCode);
        Assert.Equal("application/problem+json", result.ContentType);
        Assert.Equal(new PublicError(status, code, error.Description, SafeTraceId.Resolve(context)), result.Value);
    }

    [Fact]
    public void An_unlisted_error_kind_answers_400_to_the_console_and_503_to_the_merchant()
    {
        var context = new DefaultHttpContext();
        var unexpected = Error.Unexpected("Probe.Unexpected", "Unlisted kind.");

        var console = Assert.IsType<JsonHttpResult<PublicError>>(LicensingProblems.Problem(context, unexpected));
        var merchant = Assert.IsType<JsonHttpResult<PublicError>>(LicensingProblems.MerchantFailure(context, unexpected));

        Assert.Equal(400, console.StatusCode);
        Assert.Equal(503, merchant.StatusCode);
    }
}
