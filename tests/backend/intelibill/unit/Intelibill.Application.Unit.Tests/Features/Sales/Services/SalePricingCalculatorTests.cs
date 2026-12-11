using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services;

public partial class SalePricingCalculatorTests
{
    private static readonly Guid ShopId = Guid.NewGuid();
    private static readonly DateTimeOffset SaleTime = new(2026, 05, 10, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(20, false)]
    [InlineData(20.01, true)]
    public async Task Calculate_InclusiveCapacityBoundary(decimal discount, bool rejected)
    {
        var result = await CreateCalculatorWithRules([]).CalculateAsync(new SalePricingCalculationRequest(
            ShopId, SaleTime, [Line(costPrice: 100m, salesPrice: 141.60m, taxRatePercent: 18m, taxIncluded: true,
                itemDiscount: new InstantDiscount(InstantDiscountType.Flat, discount))], None()));
        Assert.Equal(rejected, result.IsError);
        if (!rejected)
        {
            Assert.Equal(100m, result.Value.Lines[0].TaxableAmount);
        }
    }

    [Theory]
    [InlineData(118, true)]
    [InlineData(100, false)]
    public async Task Calculate_OutputTaxCannotFundDiscount(decimal price, bool inclusive)
    {
        var result = await CreateCalculatorWithRules([]).CalculateAsync(new SalePricingCalculationRequest(
            ShopId, SaleTime, [Line(quantity: 1m, salesPrice: price, taxRatePercent: 18m, taxIncluded: inclusive, costPrice: 100m,
                itemDiscount: new InstantDiscount(InstantDiscountType.Flat, 10m))], None()));
        Assert.True(result.IsError);
        Assert.Contains("90", result.FirstError.Description);
        Assert.Contains("100", result.FirstError.Description);
        Assert.Contains("10", result.FirstError.Description);
    }

    [Theory]
    [InlineData(false, 200, 80)]
    [InlineData(true, 236, 84)]
    public async Task Calculate_FractionalMixedRates_CapsAndConservesDiscount(bool inclusive, decimal firstPrice, decimal secondPrice)
    {
        var result = await CreateCalculatorWithRules([]).CalculateAsync(new SalePricingCalculationRequest(
            ShopId, SaleTime,
            [Line(
                quantity: .5m,
                salesPrice: firstPrice,
                taxRatePercent: 18m,
                taxIncluded: inclusive,
                costPrice: 190m), Line(
                    quantity: 1.25m,
                    salesPrice: secondPrice,
                    taxRatePercent: 5m,
                    taxIncluded: inclusive,
                    costPrice: 40m)],
            new InstantDiscount(InstantDiscountType.Flat, 20m)));
        Assert.False(result.IsError);
        Assert.Equal(5m, result.Value.Lines[0].SaleDiscountAmount);
        Assert.Equal(15m, result.Value.Lines[1].SaleDiscountAmount);
        Assert.Equal(95m, result.Value.Lines[0].TaxableAmount);
        Assert.Equal(85m, result.Value.Lines[1].TaxableAmount);
    }

    [Fact]
    public async Task Calculate_WhenTaxExclusive_ComputesTaxAfterDiscounts()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 2m, salesPrice: 100m, taxRatePercent: 18m, taxIncluded: false),
            ],
            SaleDiscount: None()));

        Assert.False(result.IsError);
        var line = Assert.Single(result.Value.Lines);
        Assert.Equal(200m, line.PreTaxAmountBeforeDiscount);
        Assert.Equal(0m, line.ItemDiscountAmount);
        Assert.Equal(0m, line.SaleDiscountAmount);
        Assert.Equal(200m, line.TaxableAmount);
        Assert.Equal(36m, line.TaxAmount);
        Assert.Equal(236m, line.TotalAmount);
        Assert.Equal(236m, result.Value.TotalAmount);
    }

    [Fact]
    public async Task Calculate_WhenTaxIncluded_ExtractsPreTaxBeforeDiscount()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 2m, salesPrice: 118m, taxRatePercent: 18m, taxIncluded: true),
            ],
            SaleDiscount: None()));

        Assert.False(result.IsError);
        var line = Assert.Single(result.Value.Lines);
        Assert.Equal(200m, line.PreTaxAmountBeforeDiscount);
        Assert.Equal(36m, line.TaxAmount);
        Assert.Equal(236m, line.TotalAmount);
    }

    [Fact]
    public async Task Calculate_WhenTaxIncludedAndOnlyGrossPriceIsAboveCost_RejectsSale()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 1m, salesPrice: 24m, taxRatePercent: 40m, taxIncluded: true, costPrice: 18m),
            ],
            SaleDiscount: None()));

        Assert.True(result.IsError);
        Assert.Equal("SalePricing.BelowCost", result.FirstError.Code);
    }

    [Fact]
    public async Task Calculate_WhenTaxIncluded_PreservesGrossShelfPriceAfterTaxRounding()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 19m, salesPrice: 24m, taxRatePercent: 40m, taxIncluded: true, costPrice: 16m),
            ],
            SaleDiscount: None()));

        Assert.False(result.IsError);
        var line = Assert.Single(result.Value.Lines);
        Assert.Equal(325.71m, line.TaxableAmount);
        Assert.Equal(130.29m, line.TaxAmount);
        Assert.Equal(456m, line.TotalAmount);
        Assert.Equal(456m, result.Value.TotalAmount);
    }

    [Fact]
    public async Task Calculate_WhenTaxIncluded_ReturnsNetDiscountCapacity()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 1m, salesPrice: 24m, taxRatePercent: 40m, taxIncluded: true, costPrice: 16m),
            ],
            SaleDiscount: None()));

        Assert.False(result.IsError);
        var line = Assert.Single(result.Value.Lines);
        Assert.Equal(1.14m, line.MaxAllowedItemDiscountFlat);
    }

    [Fact]
    public async Task Calculate_WhenTaxIncludedAndDiscountWouldMakeGrossBelowCost_ReturnsError()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(
                    quantity: 1m,
                    salesPrice: 24m,
                    taxRatePercent: 40m,
                    taxIncluded: true,
                    costPrice: 18m,
                    itemDiscount: new InstantDiscount(InstantDiscountType.Flat, 5m)),
            ],
            SaleDiscount: None()));

        Assert.True(result.IsError);
        Assert.Equal("SalePricing.ItemDiscountBelowCost", result.FirstError.Code);
    }

    [Fact]
    public async Task Calculate_WhenTaxIncludedAndGrossPriceIsBelowCost_ReturnsError()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 1m, salesPrice: 24m, taxRatePercent: 40m, taxIncluded: true, costPrice: 25m),
            ],
            SaleDiscount: None()));

        Assert.True(result.IsError);
        Assert.Equal("SalePricing.BelowCost", result.FirstError.Code);
    }

    [Fact]
    public async Task Calculate_AppliesItemPercentageDiscountBeforeTax()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 1m, salesPrice: 100m, taxRatePercent: 18m, taxIncluded: false, costPrice: 70m,
                    itemDiscount: new InstantDiscount(InstantDiscountType.Percentage, 10m)),
            ],
            SaleDiscount: None()));

        Assert.False(result.IsError);
        var line = Assert.Single(result.Value.Lines);
        Assert.Equal(100m, line.PreTaxAmountBeforeDiscount);
        Assert.Equal(10m, line.ItemDiscountAmount);
        Assert.Equal(90m, line.TaxableAmount);
        Assert.Equal(16.2m, line.TaxAmount);
        Assert.Equal(106.2m, line.TotalAmount);
    }

    [Fact]
    public async Task Calculate_RejectsItemDiscountThatWouldGoBelowCost()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 1m, salesPrice: 100m, taxRatePercent: 0m, taxIncluded: false, costPrice: 95m,
                    itemDiscount: new InstantDiscount(InstantDiscountType.Flat, 10m)),
            ],
            SaleDiscount: None()));

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task Calculate_ReturnsMaxAllowedItemDiscountsPerLine()
    {
        var calculator = CreateCalculatorWithRules([]);

        var result = await calculator.CalculateAsync(new SalePricingCalculationRequest(
            ShopId,
            SaleTime,
            [
                Line(quantity: 1m, salesPrice: 100m, taxRatePercent: 0m, taxIncluded: false, costPrice: 70m),
            ],
            SaleDiscount: None()));

        Assert.False(result.IsError);
        var line = Assert.Single(result.Value.Lines);
        Assert.Equal(30m, line.MaxAllowedItemDiscountFlat);
        Assert.Equal(30m, line.MaxAllowedItemDiscountPercent);
    }
}
