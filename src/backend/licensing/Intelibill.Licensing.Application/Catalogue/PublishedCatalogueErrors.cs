using ErrorOr;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The refusals of the merchant's published catalogue reads.</summary>
public static class PublishedCatalogueErrors
{
    public static Error PlanVersionNotFound => Error.NotFound("Billing.PlanVersionNotFound", "The plan version was not found.");
}
