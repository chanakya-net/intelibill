using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

/// <summary>
/// Lifecycle record for one GST return period (<c>GSTR-1</c>, <c>IFF</c> or <c>GSTR-3B</c>) of a shop's GSTIN.
/// Moves <see cref="GstReturnStatus.Open"/> → <see cref="GstReturnStatus.Prepared"/> → <see cref="GstReturnStatus.Filed"/>;
/// <see cref="GstReturnStatus.Filed"/> is terminal and retains the canonical figures snapshot and portal ARN.
/// </summary>
public sealed class GstReturnPeriod : BaseEntity
{
    public const int MaxReasonLength = 500;

    public Guid ShopId { get; private set; }
    public string Gstin { get; private set; } = string.Empty;
    public GstReturnType ReturnType { get; private set; }
    public GstPeriodKind PeriodKind { get; private set; }
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public GstReturnStatus Status { get; private set; } = GstReturnStatus.Open;

    public DateTimeOffset? PreparedAt { get; private set; }
    public Guid? PreparedByUserId { get; private set; }
    public string? PreparedFiguresJson { get; private set; }
    public string? PreparedHash { get; private set; }

    public DateTimeOffset? FiledAt { get; private set; }
    public DateOnly? FiledOn { get; private set; }
    public Guid? FiledByUserId { get; private set; }
    public string? Arn { get; private set; }
    public string? FiledFiguresJson { get; private set; }
    public string? FiledHash { get; private set; }

    public uint Version { get; private set; }

    private GstReturnPeriod() { }

    public static GstReturnPeriod Open(
        Guid shopId,
        string gstin,
        GstReturnType returnType,
        GstPeriodKind periodKind,
        DateOnly periodStart)
    {
        if (shopId == Guid.Empty)
        {
            throw new ArgumentException("Shop id is required.", nameof(shopId));
        }

        var normalizedGstin = Common.Gstin.Normalize(gstin);
        if (normalizedGstin is null || !Common.Gstin.IsValid(normalizedGstin))
        {
            throw new ArgumentException("A valid 15-character GSTIN is required.", nameof(gstin));
        }

        if (!Enum.IsDefined(returnType))
        {
            throw new ArgumentOutOfRangeException(nameof(returnType));
        }

        if (!Enum.IsDefined(periodKind))
        {
            throw new ArgumentOutOfRangeException(nameof(periodKind));
        }

        if (periodStart.Day != 1)
        {
            throw new ArgumentException("Period start must be the first day of a month.", nameof(periodStart));
        }

        if (periodKind == GstPeriodKind.Quarter && !GstReturnPeriodRules.IsQuarterStart(periodStart))
        {
            throw new ArgumentException("Quarter period must start in April, July, October or January.", nameof(periodStart));
        }

        if (returnType == GstReturnType.Iff
            && (periodKind != GstPeriodKind.Month || !GstReturnPeriodRules.IsIffEligibleMonth(periodStart)))
        {
            throw new ArgumentException("IFF applies only to months 1 and 2 of a quarter.", nameof(periodStart));
        }

        return new GstReturnPeriod
        {
            ShopId = shopId,
            Gstin = normalizedGstin,
            ReturnType = returnType,
            PeriodKind = periodKind,
            PeriodStart = periodStart,
            PeriodEnd = GstReturnPeriodRules.PeriodEndOf(periodKind, periodStart),
            Status = GstReturnStatus.Open,
        };
    }

    public ErrorOr<GstReturnPeriodEvent> Prepare(
        GstReturnFigures figures,
        Guid actorUserId,
        DateTimeOffset now,
        DateOnly today,
        string? expectedHash = null)
    {
        ArgumentNullException.ThrowIfNull(figures);

        if (Status == GstReturnStatus.Filed)
        {
            return Errors.GstReturn.AlreadyFiled;
        }

        if (PeriodEnd >= today)
        {
            return Errors.GstReturn.PeriodNotEnded;
        }

        var normalizedCurrentHash = GstArn.NormalizeHash(figures.Hash);
        if (normalizedCurrentHash is null || !GstArn.IsValidHash(normalizedCurrentHash))
        {
            throw new ArgumentException("Figures hash must be a 64-character lowercase hex SHA-256 digest.", nameof(figures));
        }

        if (expectedHash is not null)
        {
            var normalizedExpected = GstArn.NormalizeHash(expectedHash);
            if (!string.Equals(normalizedExpected, normalizedCurrentHash, StringComparison.Ordinal))
            {
                return Errors.GstReturn.FiguresChanged;
            }
        }

        Status = GstReturnStatus.Prepared;
        PreparedAt = now;
        PreparedByUserId = actorUserId;
        PreparedHash = normalizedCurrentHash;
        PreparedFiguresJson = ReturnType == GstReturnType.Gstr3b ? figures.CanonicalJson : null;

        AddDomainEvent(new GstReturnPreparedDomainEvent(
            ShopId,
            Id,
            Gstin,
            ReturnType,
            PeriodKind,
            PeriodStart,
            PeriodEnd,
            normalizedCurrentHash));

        return GstReturnPeriodEvent.Record(
            this,
            GstReturnEventAction.Prepared,
            normalizedCurrentHash,
            arn: null,
            reason: null,
            actorUserId,
            now);
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public ErrorOr<GstReturnPeriodEvent> File(
        GstReturnFigures current,
        string expectedHash,
        string arn,
        DateOnly filedOn,
        Guid actorUserId,
        DateTimeOffset now,
        DateOnly today)
#pragma warning restore IB1004
    {
        ArgumentNullException.ThrowIfNull(current);

        if (Status == GstReturnStatus.Filed)
        {
            return Errors.GstReturn.AlreadyFiled;
        }

        if (Status != GstReturnStatus.Prepared || PreparedHash is null)
        {
            return Errors.GstReturn.NotPrepared;
        }

        var normalizedArn = GstArn.Normalize(arn);
        if (normalizedArn is null || !GstArn.IsValid(normalizedArn))
        {
            return Errors.GstReturn.ArnInvalid;
        }

        if (filedOn <= PeriodEnd || filedOn > today)
        {
            return Errors.GstReturn.FiledOnInvalid;
        }

        var normalizedExpected = GstArn.NormalizeHash(expectedHash);
        var normalizedCurrent = GstArn.NormalizeHash(current.Hash);
        if (normalizedCurrent is null || !GstArn.IsValidHash(normalizedCurrent))
        {
            throw new ArgumentException("Figures hash must be a 64-character lowercase hex SHA-256 digest.", nameof(current));
        }

        if (!string.Equals(normalizedExpected, PreparedHash, StringComparison.Ordinal)
            || !string.Equals(normalizedCurrent, PreparedHash, StringComparison.Ordinal))
        {
            return Errors.GstReturn.FiguresChanged;
        }

        Status = GstReturnStatus.Filed;
        FiledAt = now;
        FiledOn = filedOn;
        FiledByUserId = actorUserId;
        Arn = normalizedArn;
        FiledFiguresJson = current.CanonicalJson;
        FiledHash = normalizedCurrent;

        AddDomainEvent(new GstReturnFiledDomainEvent(
            ShopId,
            Id,
            Gstin,
            ReturnType,
            PeriodKind,
            PeriodStart,
            PeriodEnd,
            normalizedArn,
            filedOn,
            normalizedCurrent));

        return GstReturnPeriodEvent.Record(
            this,
            GstReturnEventAction.Filed,
            normalizedCurrent,
            normalizedArn,
            reason: null,
            actorUserId,
            now);
    }

    public GstReturnPeriodEvent RecordPostingReopenAcknowledged(
        string reason,
        Guid actorUserId,
        DateTimeOffset now)
    {
        if (Status != GstReturnStatus.Filed)
        {
            throw new InvalidOperationException("Posting reopen acknowledgement can only be recorded on a filed GST return.");
        }

        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxReasonLength)
        {
            throw new ArgumentException("A non-empty reason of up to 500 characters is required.", nameof(reason));
        }

        AddDomainEvent(new GstReturnPostingReopenAcknowledgedDomainEvent(
            ShopId,
            Id,
            Gstin,
            ReturnType,
            PeriodStart,
            PeriodEnd,
            Arn,
            trimmed));

        return GstReturnPeriodEvent.Record(
            this,
            GstReturnEventAction.PostingReopenAcknowledged,
            FiledHash,
            Arn,
            trimmed,
            actorUserId,
            now);
    }
}
