namespace Intelibill.Licensing.Application.Notifications;

/// <summary>Durable budget for anonymous billing contact proof confirmations, shared by every replica.</summary>
public interface IContactProofBudget
{
    /// <summary>Takes one attempt. Returns when the window reopens once the budget is spent, otherwise null.</summary>
    Task<DateTimeOffset?> TakeAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
