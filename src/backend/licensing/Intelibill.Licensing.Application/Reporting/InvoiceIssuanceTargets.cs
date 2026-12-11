namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// The invoice issuance target policy as a dispatched handler takes it. The policy is a singleton, which Wolverine
/// would resolve once into the generated handler class; registered scoped, this wrapper is located from the message's
/// scope.
/// </summary>
public sealed record InvoiceIssuanceTargets(IInvoiceIssuanceTargetPolicy Policy);
