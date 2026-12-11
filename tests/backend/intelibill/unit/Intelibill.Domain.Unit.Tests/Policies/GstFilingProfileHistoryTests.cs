using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;

namespace Intelibill.Domain.Unit.Tests.Policies;

public sealed class GstFilingProfileHistoryTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ActorId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);

    private static GstFilingProfileHistory CreateSut(params ShopGstFilingProfileRevision[] revisions) =>
        new(revisions);

    private static ShopGstFilingProfileRevision MakeRevision(
        int revision,
        DateOnly effectiveFrom,
        GstFilingFrequency frequency,
        AggregateTurnoverBand band,
        string reason = "Initial declaration") =>
        ShopGstFilingProfileRevision.Record(
            ShopId,
            revision,
            effectiveFrom,
            frequency,
            band,
            ActorId,
            Now,
            reason);

    private static Shop CreateShopWithRegime(TaxRegime regime)
    {
        var shop = Shop.Create("Green Mart", "12 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        if (regime == TaxRegime.NotDeclared)
        {
            return shop;
        }

        var gstin = regime == TaxRegime.Unregistered ? null : "29AAPFU0939F1ZR";
        var eInvoice = regime == TaxRegime.Regular ? EInvoiceStatus.BelowThreshold : EInvoiceStatus.NotAttested;
        var declared = shop.DeclareTaxProfile("Green Mart", "29", regime, gstin, "A", eInvoice, ActorId, Now);
        Assert.False(declared.IsError);
        return shop;
    }

    [Fact]
    public void InForceOn_BeforeFirstRevision_ReturnsNull()
    {
        var sut = CreateSut(
            MakeRevision(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore));

        Assert.Null(sut.InForceOn(new DateOnly(2026, 3, 31)));
    }

    [Fact]
    public void InForceOn_PicksGreatestEffectiveFromNotAfterDate_AndHighestRevisionOnTie()
    {
        var rev1 = MakeRevision(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore);
        var rev2 = MakeRevision(2, new DateOnly(2026, 4, 1), GstFilingFrequency.Quarterly, AggregateTurnoverBand.UpToFiveCrore);
        var rev3 = MakeRevision(3, new DateOnly(2026, 7, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore);
        var sut = CreateSut(rev3, rev1, rev2);

        Assert.Equal(3, sut.LatestRevision);
        Assert.Equal(2, sut.InForceOn(new DateOnly(2026, 4, 1))?.Revision);
        Assert.Equal(2, sut.InForceOn(new DateOnly(2026, 6, 30))?.Revision);
        Assert.Equal(3, sut.InForceOn(new DateOnly(2026, 7, 1))?.Revision);
        Assert.Equal(3, sut.InForceOn(new DateOnly(2026, 12, 31))?.Revision);
    }

    [Theory]
    [InlineData(TaxRegime.NotDeclared)]
    [InlineData(TaxRegime.Unregistered)]
    [InlineData(TaxRegime.Composition)]
    public void Declare_NonRegularRegime_ReturnsRegularRegimeRequired(TaxRegime regime)
    {
        var sut = CreateSut();
        var input = new GstFilingDeclaration(
            new DateOnly(2026, 4, 1),
            GstFilingFrequency.Monthly,
            AggregateTurnoverBand.UpToFiveCrore,
            "Initial filing profile");

        var result = sut.Declare(ShopId, input, regime, null, Today, ActorId, Now);

        Assert.True(result.IsError);
        Assert.Equal(Errors.GstFilingProfile.RegularRegimeRequired.Code, result.FirstError.Code);
    }

    [Fact]
    public void Declare_UndefinedFrequencyOrBand_ReturnsRequiredErrors()
    {
        var sut = CreateSut();

        var missingFrequency = sut.Declare(
            ShopId,
            new GstFilingDeclaration(new DateOnly(2026, 4, 1), (GstFilingFrequency)99, AggregateTurnoverBand.UpToFiveCrore, "Reason"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.FrequencyRequired.Code, missingFrequency.FirstError.Code);

        var missingBand = sut.Declare(
            ShopId,
            new GstFilingDeclaration(new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, (AggregateTurnoverBand)99, "Reason"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.TurnoverBandRequired.Code, missingBand.FirstError.Code);
    }

    [Fact]
    public void Declare_EffectiveFromNotFirstOfMonth_ReturnsEffectiveFromNotMonthStart()
    {
        var sut = CreateSut();
        var input = new GstFilingDeclaration(
            new DateOnly(2026, 4, 15),
            GstFilingFrequency.Monthly,
            AggregateTurnoverBand.UpToFiveCrore,
            "Initial");

        var result = sut.Declare(ShopId, input, TaxRegime.Regular, null, Today, ActorId, Now);

        Assert.Equal(Errors.GstFilingProfile.EffectiveFromNotMonthStart.Code, result.FirstError.Code);
    }

    [Fact]
    public void Declare_QuarterlyWithAboveFiveCrore_ReturnsQuarterlyRequiresSmallTurnover()
    {
        var sut = CreateSut();
        var input = new GstFilingDeclaration(
            new DateOnly(2026, 4, 1),
            GstFilingFrequency.Quarterly,
            AggregateTurnoverBand.AboveFiveCrore,
            "Attempt QRMP above threshold");

        var result = sut.Declare(ShopId, input, TaxRegime.Regular, null, Today, ActorId, Now);

        Assert.Equal(Errors.GstFilingProfile.QuarterlyRequiresSmallTurnover.Code, result.FirstError.Code);
    }

    [Fact]
    public void Declare_FrequencyChanges_RequireQuarterStart_ExceptNewRegistrantFirstDeclaration()
    {
        var empty = CreateSut();
        var midQuarterFirst = empty.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 5, 1),
                GstFilingFrequency.Quarterly,
                AggregateTurnoverBand.UpToFiveCrore,
                "New GSTIN"),
            TaxRegime.Regular,
            new DateOnly(2026, 5, 12),
            Today,
            ActorId,
            Now);
        Assert.False(midQuarterFirst.IsError);
        Assert.Equal(1, midQuarterFirst.Value.Revision);

        var midQuarterWithoutRegMonth = empty.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 5, 1),
                GstFilingFrequency.Quarterly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Not reg month"),
            TaxRegime.Regular,
            new DateOnly(2026, 2, 10),
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.FrequencyChangeNotAtQuarterStart.Code, midQuarterWithoutRegMonth.FirstError.Code);

        VerifyMonthlyRevisionChange();
    }

    private static void VerifyMonthlyRevisionChange()
    {
        var existingMonthly = CreateSut(
            MakeRevision(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore));

        var optInAtQuarterStart = existingMonthly.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 7, 1),
                GstFilingFrequency.Quarterly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Opt into QRMP"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.False(optInAtQuarterStart.IsError);
        Assert.Equal(2, optInAtQuarterStart.Value.Revision);

        var optInMidQuarter = existingMonthly.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 8, 1),
                GstFilingFrequency.Quarterly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Invalid opt-in"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.FrequencyChangeNotAtQuarterStart.Code, optInMidQuarter.FirstError.Code);

        var existingQuarterly = CreateSut(
            MakeRevision(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Quarterly, AggregateTurnoverBand.UpToFiveCrore));
        var optOutMidQuarter = existingQuarterly.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 5, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Mid-quarter opt-out"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.FrequencyChangeNotAtQuarterStart.Code, optOutMidQuarter.FirstError.Code);
    }

    [Fact]
    public void Declare_TurnoverBandChange_AllowedOnAprilFirst_RefusedOnOtherMonths()
    {
        var sut = CreateSut(
            MakeRevision(1, new DateOnly(2025, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore));

        var onMay = sut.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 5, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.AboveFiveCrore,
                "Crossed 5 Cr"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.TurnoverBandChangeNotAtYearStart.Code, onMay.FirstError.Code);

        var onApril = sut.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 4, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.AboveFiveCrore,
                "FY 2025-26 AATO > 5 Cr"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.False(onApril.IsError);
        Assert.Equal(2, onApril.Value.Revision);
    }

    [Fact]
    public void Declare_BeforeGstBegan_IsRefused()
    {
        var result = CreateSut().Declare(
            ShopId,
            new GstFilingDeclaration(DateOnly.MinValue, GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore, "Omitted date"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);

        Assert.Equal(Errors.GstFilingProfile.EffectiveFromBeforeGst.Code, result.FirstError.Code);
    }

    [Fact]
    public void InForceOn_MidQuarterQuarterlyOpening_CoversTheWholeQuarter()
    {
        var sut = CreateSut(
            MakeRevision(1, new DateOnly(2026, 5, 1), GstFilingFrequency.Quarterly, AggregateTurnoverBand.UpToFiveCrore));

        Assert.Equal(1, sut.InForceOn(new DateOnly(2026, 4, 1))?.Revision);
        Assert.Null(sut.InForceOn(new DateOnly(2026, 3, 31)));
    }

    [Fact]
    public void InForceOn_MidQuarterMonthlyOpening_DoesNotCoverEarlierMonths()
    {
        var sut = CreateSut(
            MakeRevision(1, new DateOnly(2026, 5, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore));

        Assert.Null(sut.InForceOn(new DateOnly(2026, 4, 30)));
    }

    [Fact]
    public void Declare_BeforeRegistrationMonthOrOverTwelveMonthsAhead_IsRefused()
    {
        var sut = CreateSut();

        var beforeRegistration = sut.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 4, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Too early"),
            TaxRegime.Regular,
            new DateOnly(2026, 5, 10),
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.EffectiveFromBeforeRegistration.Code, beforeRegistration.FirstError.Code);

        var exactlyTwelveMonths = sut.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2027, 6, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Boundary ok"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.False(exactlyTwelveMonths.IsError);

        var thirteenMonthsAhead = sut.Declare(
            ShopId,
            new GstFilingDeclaration(new DateOnly(2027, 7, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore, "Too far"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.EffectiveFromTooFarAhead.Code, thirteenMonthsAhead.FirstError.Code);
    }

    [Fact]
    public void Declare_InvalidReasonOrUnchangedProfile_IsRefused()
    {
        var empty = CreateSut();
        var blankReason = empty.Declare(
            ShopId,
            new GstFilingDeclaration(new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore, "   "),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.ReasonRequired.Code, blankReason.FirstError.Code);

        var nullByteReason = empty.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 4, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.UpToFiveCrore,
                "Bad\0reason"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.ReasonRequired.Code, nullByteReason.FirstError.Code);

        var tooLongReason = empty.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 4, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.UpToFiveCrore,
                new string('R', 501)),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.ReasonRequired.Code, tooLongReason.FirstError.Code);

        var existing = CreateSut(
            MakeRevision(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.UpToFiveCrore));
        var unchanged = existing.Declare(
            ShopId,
            new GstFilingDeclaration(
                new DateOnly(2026, 7, 1),
                GstFilingFrequency.Monthly,
                AggregateTurnoverBand.UpToFiveCrore,
                "No actual change"),
            TaxRegime.Regular,
            null,
            Today,
            ActorId,
            Now);
        Assert.Equal(Errors.GstFilingProfile.Unchanged.Code, unchanged.FirstError.Code);
    }

    [Fact]
    public void Shop_DeclareGstRegistrationDate_ValidatesRegimeAndBounds()
    {
        var unregistered = CreateShopWithRegime(TaxRegime.Unregistered);
        var onUnregistered = unregistered.DeclareGstRegistrationDate(new DateOnly(2025, 4, 1), Today);
        Assert.Equal(Errors.GstFilingProfile.RegistrationDateNotApplicable.Code, onUnregistered.FirstError.Code);

        var regular = CreateShopWithRegime(TaxRegime.Regular);
        var beforeGst = regular.DeclareGstRegistrationDate(new DateOnly(2017, 6, 30), Today);
        Assert.Equal(Errors.GstFilingProfile.RegistrationDateInvalid.Code, beforeGst.FirstError.Code);

        var inFuture = regular.DeclareGstRegistrationDate(Today.AddDays(1), Today);
        Assert.Equal(Errors.GstFilingProfile.RegistrationDateInFuture.Code, inFuture.FirstError.Code);

        var valid = regular.DeclareGstRegistrationDate(new DateOnly(2017, 7, 1), Today);
        Assert.False(valid.IsError);
        Assert.Equal(new DateOnly(2017, 7, 1), regular.GstRegistrationDate);

        var cleared = regular.DeclareGstRegistrationDate(null, Today);
        Assert.False(cleared.IsError);
        Assert.Null(regular.GstRegistrationDate);

        var composition = CreateShopWithRegime(TaxRegime.Composition);
        var onComposition = composition.DeclareGstRegistrationDate(new DateOnly(2024, 1, 1), Today);
        Assert.False(onComposition.IsError);
        Assert.Equal(new DateOnly(2024, 1, 1), composition.GstRegistrationDate);

        var switchedToUnregistered = composition.DeclareTaxProfile(
            "Green Mart",
            "29",
            TaxRegime.Unregistered,
            null,
            "A",
            EInvoiceStatus.NotAttested,
            ActorId,
            Now);
        Assert.False(switchedToUnregistered.IsError);
        Assert.Null(composition.GstRegistrationDate);
    }
}
