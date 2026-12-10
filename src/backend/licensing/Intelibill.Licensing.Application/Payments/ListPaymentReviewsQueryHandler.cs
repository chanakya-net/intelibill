using ErrorOr;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Lists an account's payment review cases; the store checks live payment authority in its own scope.</summary>
public sealed class ListPaymentReviewsQueryHandler(IPaymentReviewStore store)
{
    public Task<ErrorOr<IReadOnlyList<UnmatchedPayment>>> Handle(ListPaymentReviewsQuery message, CancellationToken ct)
    {
        var (caller, account, order, after) = message;
        return store.ListAsync(caller, account, order, after, ct);
    }
}
