using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr3b;

public sealed class Gstr3bWorksheetBuilderTests
{
    [Fact]
    public void OutwardBooksUseSignedRowsAndMissingComparisonStaysUnavailable()
    {
        var sources = EmptySources() with
        {
            Outward =
            [
                new(GstSupplyClass.Taxable, true, false, "33", GstBuyerRegistrationType.Unregistered, new(1000, 180, 0, 0, 0)),
                new(GstSupplyClass.Taxable, true, false, "33", GstBuyerRegistrationType.Unregistered, new(-200, -36, 0, 0, 0)),
                new(GstSupplyClass.Exempt, false, false, "", GstBuyerRegistrationType.Regular, new(80, 0, 0, 0, 0)),
            ],
        };

        var figures = CreateSut().Build(sources);

        var taxable = Assert.Single(figures.Rows, row => row.Code == "R31a");
        Assert.Equal(new Gstr3bAmounts(800, 144, 0, 0, 0), taxable.Books);
        Assert.Null(taxable.AutoPopulated);
        Assert.Null(taxable.Difference);
        Assert.Equal(taxable.Books, Assert.Single(figures.PosRows).Books);
        Assert.Equal(80m, Assert.Single(figures.Rows, row => row.Code == "R31c").Books?.TaxableValue);
    }

    [Fact]
    public void GrossAndReversalsRetainBlockedAndDeferredCreditWithoutNetClaim()
    {
        var sources = EmptySources() with
        {
            InwardComparison = new(null, null, new(0, 30, 0, 0, 0), new(0, 180, 0, 0, 0), new(0, 90, 0, 0, 0)),
        };

        var figures = CreateSut().Build(sources);
        Assert.Equal(300m, Assert.Single(figures.Rows, row => row.Code == "R4A5").Books?.Igst);
        Assert.Equal(180m, Assert.Single(figures.Rows, row => row.Code == "R4B1").Books?.Igst);
        Assert.Equal(90m, Assert.Single(figures.Rows, row => row.Code == "R4B2").Books?.Igst);
        Assert.Equal(30m, Assert.Single(figures.Rows, row => row.Code == "R4C").Books?.Igst);
    }

    [Fact]
    public void ReverseChargeLiabilityDoesNotAutomaticallyBecomeInputCredit()
    {
        var sources = EmptySources() with
        {
            Inward =
            [
                new(GstSupplyClass.Taxable, SupplierRegistrationType.Unregistered, false, true,
                    ItcEligibility.Eligible, new(1000, 0, 25, 25, 0)),
            ],
            RcmDocuments = [new(Guid.NewGuid(), "GTA-1", new DateOnly(2026, 11, 1))],
        };

        var figures = CreateSut().Build(sources);
        Assert.Equal(25m, Assert.Single(figures.Rows, row => row.Code == "R31d").Books?.Cgst);
        Assert.Equal(0m, Assert.Single(figures.Rows, row => row.Code == "R4A3").Books?.Cgst);
        Assert.Contains(figures.Checklist, item => item.Code == "RcmOffsetUnverified");
    }

    [Fact]
    public void DocumentedOffsetIncreasesNetCreditInTheClaimPeriod()
    {
        var document = Guid.NewGuid();
        var offset = Gstr3bAdjustment.Record(
            (Guid.NewGuid(), Guid.NewGuid()),
            (Gstr3bRowCode.R4A3, Gstr3bAdjustmentBasis.RcmOffset, new(0, 0, 25, 25, 0)),
            "Cash ledger offset for GTA-1",
            (Guid.NewGuid(), DateTimeOffset.UnixEpoch),
            document, "OFFSET-1");
        Assert.False(offset.IsError);
        var sources = EmptySources() with
        {
            Inward =
            [
                new(GstSupplyClass.Taxable, SupplierRegistrationType.Unregistered, false, true,
                    ItcEligibility.Eligible, new(1000, 0, 25, 25, 0)),
            ],
            Adjustments = [offset.Value],
            RcmClaimCaps = new Dictionary<Guid, Gstr3bAmounts> { [document] = new(0, 0, 25, 25, 0) },
        };

        var figures = CreateSut().Build(sources);
        Assert.Equal(25m, Assert.Single(figures.Rows, row => row.Code == "R4A3").Books?.Sgst);
        Assert.Equal(25m, Assert.Single(figures.Rows, row => row.Code == "R4C").Books?.Sgst);
        Assert.DoesNotContain(figures.Checklist, item => item.Code == "RcmOffsetUnverified");

        var afterVoid = CreateSut().Build(sources with { RcmClaimCaps = new Dictionary<Guid, Gstr3bAmounts>() });
        Assert.Equal(0, Assert.Single(afterVoid.Rows, row => row.Code == "R4A3").Books?.Sgst);
        Assert.Contains(afterVoid.Checklist, item => item.Code == "RcmOffsetExceedsEligible");
    }

    private static Gstr3bWorksheetBuilder CreateSut() => new(Options.Create(new Gstr3bOptions()));

    private static Gstr3bSources EmptySources() =>
        new(null, new DateOnly(2026, 12, 7), [], [],
            new("Missing", default, 0, 0, new Dictionary<string, Gstr3bAmounts>(), false),
            new(null, null, default, default, default),
            new(0, 0, default, default, [], []), [], 0, 0);
}
