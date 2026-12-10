namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>
/// The credential secrets as a dispatched handler takes them. The secrets service is a singleton, which Wolverine would
/// resolve once into the generated handler class; registered scoped, this wrapper is located from the message's scope.
/// </summary>
public sealed record AdminCredentialSecrets(IBootstrapSecrets Secrets);
