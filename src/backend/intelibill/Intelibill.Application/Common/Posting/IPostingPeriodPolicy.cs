using ErrorOr;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Common.Posting;

/// <summary>
/// The fence every posting passes before it writes a business date: it refuses a closed month,
/// holds a shared lock on the month's row until the caller's transaction ends, and assigns the
/// outward GST return months (<see cref="GstReporting"/>) under the same locks.
/// </summary>
/// <remarks>
/// <para>
/// A close or GST return filing takes the posting month row <c>FOR UPDATE</c>, so neither can commit
/// while an authorized posting is still uncommitted, and a posting that starts after a close or filing
/// committed sees the updated state. Either the posting commits before the close/filing, or it is
/// rejected or carried forward; no outward row ever commits into a filed return's period.
/// </para>
/// <para>
/// Putting the GST reporting fence and credit-note cancellation guard on this interface keeps every
/// lock acquisition at the top of each posting operation without adding dependencies to posting handlers.
/// Call it after the tenant scope is set and before the first posting write, inside the transaction
/// that carries the posting. It throws <see cref="InvalidOperationException"/> without one, because
/// the lock would otherwise be released at once and protect nothing.
/// </para>
/// </remarks>
public interface IPostingPeriodPolicy
{
    Task<ErrorOr<PostingPeriodLease>> AuthorizeForWriteAsync(
        Guid shopId,
        DateOnly businessDate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fences a posting that writes more than one business date (an expense correction voids a row
    /// in one month and records its replacement in another). The distinct months are ensured and
    /// share-locked in ascending start-date order, so two transactions touching the same two months
    /// can never wait on each other. The first refusal is returned and nothing further is locked.
    /// </summary>
    Task<ErrorOr<IReadOnlyList<PostingPeriodLease>>> AuthorizeForWriteAsync(
        Guid shopId,
        IReadOnlyCollection<DateOnly> businessDates,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks the financial months and the assigned GSTR-3B months of an inward posting in one ordered pass.
    /// An expense reversal keeps its original reporting month and refuses if that return is already filed.
    /// </summary>
    Task<ErrorOr<PostingPeriodLease>> AuthorizeForInwardWriteAsync(
        Guid shopId,
        InwardPostingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Previews the inward reporting month without opening or locking any financial period row.
    /// The write must still resolve and authorize the assignment inside its transaction.
    /// </summary>
    Task<GstReturnMonth> PreviewInwardMonthAsync(
        Guid shopId,
        DateOnly businessDate,
        string? recipientGstin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Share-locks filed GST return rows covering <paramref name="returnPeriod"/> (<c>yyyymm</c>) for
    /// <paramref name="scope"/> and refuses with <c>GstReturn.DocumentInFiledReturn</c> if the covering
    /// outward return is filed. Call inside the posting transaction after posting months are authorised.
    /// </summary>
    Task<ErrorOr<Success>> AuthorizeGstCancellationAsync(
        Guid shopId,
        int returnPeriod,
        BuyerScope scope,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Outward GST return periods (<c>yyyymm</c>) assigned under the posting fence for a business month.
/// Equal for monthly filers and unregistered shops; may diverge under QRMP when an IFF is filed.
/// </summary>
public sealed record GstReporting(int RegisteredBuyerPeriod, int OtherBuyerPeriod)
{
    public static GstReporting Natural(DateOnly monthDate)
    {
        var month = GstReturnMonth.Of(monthDate).Value;
        return new GstReporting(month, month);
    }

    public GstReturnMonth For(bool buyerIsRegistered) =>
        new(buyerIsRegistered ? RegisteredBuyerPeriod : OtherBuyerPeriod);
}

/// <summary>The open month a posting was authorized against, with the GST return months assigned under its lock.</summary>
public sealed record PostingPeriodLease(
    Guid PeriodId,
    DateOnly StartDate,
    DateOnly EndDate,
    GstReporting Gst)
{
    public InwardGstReporting Inward { get; init; } = InwardGstReporting.Natural(StartDate);

    public PostingPeriodLease(Guid periodId, DateOnly startDate, DateOnly endDate)
        : this(periodId, startDate, endDate, GstReporting.Natural(startDate))
    {
    }
}
