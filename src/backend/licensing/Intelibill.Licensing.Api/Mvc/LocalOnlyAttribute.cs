namespace Intelibill.Licensing.Api.Mvc;

/// <summary>
/// Marks a controller action that exists only in the Development and Testing environments, as a Minimal API route mapped
/// under an environment check did. Elsewhere <see cref="LocalOnlyActions"/> removes the action before routing is built,
/// so its path answers as one that was never mapped.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
internal sealed class LocalOnlyAttribute : Attribute;
