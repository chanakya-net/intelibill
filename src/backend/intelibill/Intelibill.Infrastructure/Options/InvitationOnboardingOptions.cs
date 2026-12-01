using System.ComponentModel.DataAnnotations;

namespace Intelibill.Infrastructure.Options;

public sealed class InvitationOnboardingOptions
{
    public const string SectionName = "InvitationOnboarding";

    /// <summary>
    /// Enables creating disabled pending user placeholders for previously unknown email addresses
    /// when sending shop invitations. Set to false during staged rollout until migration, API, and
    /// merchant web are deployed.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Days after a pending user's last linked invitation stopped being pending before cleanup may
    /// retire the placeholder row while keeping invitation audit history.
    /// </summary>
    [Range(1, 365)]
    public int AbandonedRetentionDays { get; set; } = 30;

    [Range(1, 500)]
    public int CleanupBatchSize { get; set; } = 50;

    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(6);
}
