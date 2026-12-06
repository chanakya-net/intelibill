using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class GstReturnPeriodTests
{
    private const string ValidGstin = "29AAPFU0939F1ZR";
    private const string ValidArn = "AA291026123456A";
    private static readonly string HashA = new('a', 64);
    private static readonly string HashB = new('b', 64);
    private static readonly Guid ShopId = Guid.NewGuid();
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly DateOnly OctStart = new(2026, 10, 1);
    private static readonly DateTimeOffset Now = new(2026, 11, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 5);

    private static GstReturnPeriod CreateOpenPeriod(
        GstReturnType type = GstReturnType.Gstr1,
        GstPeriodKind kind = GstPeriodKind.Month,
        DateOnly? start = null) =>
        GstReturnPeriod.Open(ShopId, ValidGstin, type, kind, start ?? OctStart);

    [Fact]
    public void Open_ValidatesPeriodAlignmentAndDerivesPeriodEnd()
    {
        var monthly = CreateOpenPeriod();
        Assert.Equal(new DateOnly(2026, 10, 31), monthly.PeriodEnd);
        Assert.Equal(GstReturnStatus.Open, monthly.Status);

        var quarterly = CreateOpenPeriod(GstReturnType.Gstr1, GstPeriodKind.Quarter, OctStart);
        Assert.Equal(new DateOnly(2026, 12, 31), quarterly.PeriodEnd);

        Assert.Throws<ArgumentException>(() =>
            GstReturnPeriod.Open(ShopId, ValidGstin, GstReturnType.Gstr1, GstPeriodKind.Month, new DateOnly(2026, 10, 2)));
        Assert.Throws<ArgumentException>(() =>
            GstReturnPeriod.Open(ShopId, ValidGstin, GstReturnType.Gstr1, GstPeriodKind.Quarter, new DateOnly(2026, 11, 1)));
        Assert.Throws<ArgumentException>(() =>
            GstReturnPeriod.Open(ShopId, ValidGstin, GstReturnType.Iff, GstPeriodKind.Month, new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void Prepare_BeforePeriodEnd_RefusesWithPeriodNotEnded()
    {
        var period = CreateOpenPeriod();
        var result = period.Prepare(new GstReturnFigures("{}", HashA), ActorId, Now, new DateOnly(2026, 10, 31));

        Assert.True(result.IsError);
        Assert.Equal("GstReturn.PeriodNotEnded", result.FirstError.Code);
        Assert.Equal(ErrorType.Conflict, result.FirstError.Type);
        Assert.Equal(GstReturnStatus.Open, period.Status);
    }

    [Fact]
    public void Prepare_SucceedsAndAllowsRePrepareUpdatingHash()
    {
        var period = CreateOpenPeriod();
        var first = period.Prepare(new GstReturnFigures("{\"v\":1}", HashA), ActorId, Now, Today, HashA);

        Assert.False(first.IsError);
        Assert.Equal(GstReturnStatus.Prepared, period.Status);
        Assert.Equal(HashA, period.PreparedHash);
        Assert.Equal(GstReturnEventAction.Prepared, first.Value.Action);

        var second = period.Prepare(new GstReturnFigures("{\"v\":2}", HashB), ActorId, Now.AddMinutes(5), Today, HashB);
        Assert.False(second.IsError);
        Assert.Equal(HashB, period.PreparedHash);
        Assert.Equal(HashB, second.Value.Hash);
    }

    [Fact]
    public void Prepare_WhenExpectedHashMismatches_RefusesWithFiguresChanged()
    {
        var period = CreateOpenPeriod();
        var result = period.Prepare(new GstReturnFigures("{}", HashA), ActorId, Now, Today, HashB);

        Assert.True(result.IsError);
        Assert.Equal("GstReturn.FiguresChanged", result.FirstError.Code);
    }

    [Fact]
    public void File_RequiresPreparedAndMatchingHashesAndValidArnAndDate()
    {
        var period = CreateOpenPeriod();

        var notPrepared = period.File(new GstReturnFigures("{}", HashA), HashA, ValidArn, Today, ActorId, Now, Today);
        Assert.Equal("GstReturn.NotPrepared", notPrepared.FirstError.Code);

        Assert.False(period.Prepare(new GstReturnFigures("{\"v\":1}", HashA), ActorId, Now, Today).IsError);

        var badArn = period.File(new GstReturnFigures("{\"v\":1}", HashA), HashA, "INVALID", Today, ActorId, Now, Today);
        Assert.Equal("GstReturn.ArnInvalid", badArn.FirstError.Code);

        var dateTooEarly = period.File(
            new GstReturnFigures("{\"v\":1}", HashA),
            HashA,
            ValidArn,
            new DateOnly(2026, 10, 31),
            ActorId,
            Now,
            Today);
        Assert.Equal("GstReturn.FiledOnInvalid", dateTooEarly.FirstError.Code);

        var dateInFuture = period.File(
            new GstReturnFigures("{\"v\":1}", HashA),
            HashA,
            ValidArn,
            Today.AddDays(1),
            ActorId,
            Now,
            Today);
        Assert.Equal("GstReturn.FiledOnInvalid", dateInFuture.FirstError.Code);

        var hashChanged = period.File(new GstReturnFigures("{\"v\":2}", HashB), HashA, ValidArn, Today, ActorId, Now, Today);
        Assert.Equal("GstReturn.FiguresChanged", hashChanged.FirstError.Code);

        var filed = period.File(new GstReturnFigures("{\"v\":1}", HashA), HashA, ValidArn.ToLowerInvariant(), Today, ActorId, Now, Today);
        Assert.False(filed.IsError);
        Assert.Equal(GstReturnStatus.Filed, period.Status);
        Assert.Equal(ValidArn, period.Arn);
        Assert.Equal(HashA, period.FiledHash);
        Assert.Equal("{\"v\":1}", period.FiledFiguresJson);
        Assert.Equal(GstReturnEventAction.Filed, filed.Value.Action);
    }

    [Fact]
    public void Filed_IsTerminal_RefusesFurtherPrepareOrFile_AndAllowsReopenAcknowledgementEvent()
    {
        var period = CreateOpenPeriod();
        Assert.False(period.Prepare(new GstReturnFigures("{}", HashA), ActorId, Now, Today).IsError);
        Assert.False(period.File(new GstReturnFigures("{}", HashA), HashA, ValidArn, Today, ActorId, Now, Today).IsError);

        var rePrepare = period.Prepare(new GstReturnFigures("{}", HashA), ActorId, Now, Today);
        Assert.Equal("GstReturn.AlreadyFiled", rePrepare.FirstError.Code);

        var reFile = period.File(new GstReturnFigures("{}", HashA), HashA, ValidArn, Today, ActorId, Now, Today);
        Assert.Equal("GstReturn.AlreadyFiled", reFile.FirstError.Code);

        var ack = period.RecordPostingReopenAcknowledged("Late offline sale sync", ActorId, Now.AddDays(1));
        Assert.Equal(GstReturnEventAction.PostingReopenAcknowledged, ack.Action);
        Assert.Equal("Late offline sale sync", ack.Reason);
        Assert.Equal(ValidArn, ack.Arn);
    }
}
