namespace Intelibill.Domain.Entities;

/// <summary>
/// A recovered source line (a sale return item or a sale cancellation line) whose held goods name exactly one
/// original quarantine root in <see cref="BatchDispositionChange"/>.
/// </summary>
public interface IQuarantineSource
{
    Guid Id { get; }
    Guid ShopId { get; }

    /// <summary>The <see cref="BatchDispositionChange.SourceKind"/> a root of this line records.</summary>
    string DispositionSourceKind { get; }

    /// <summary>The source document (return or cancellation) the line belongs to.</summary>
    Guid DispositionSourceId { get; }

    Guid? QuarantineChangeId { get; }
    decimal QuarantinedQuantity { get; }

    /// <summary>
    /// Records, once, that the line's held goods are exactly <paramref name="root"/>; null records a clean restoration.
    /// </summary>
    void FreezeDisposition(BatchDispositionChange? root);
}
