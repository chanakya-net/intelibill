namespace Intelibill.Licensing.Application.Refunds;

/// <summary>Provider credential time judges MFA; lifecycle time dates the commercial and access decision.</summary>
public sealed record RefundApprovalClocks(TimeProvider Session, TimeProvider Lifecycle);
