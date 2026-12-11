import { MONEY_SCALE, toScaled } from './offline-money.math';
import {
  discountCapacityPaise,
  discountCeilingFromPaise,
  evaluateOfflineSaleEconomics,
} from './offline-sale-economics';
import type { SaleExpiryLineDecision } from '../../expiry/services/expiry.models';
import type { OfflineFrozenSalePricing } from './offline-sale-core.types';
import type { OfflineSalesGstMode } from './offline-sale-pricing-calculator';
import type { SalePreviewDto } from './sale.models';

const roundAmount = (value: number) => Number(value.toFixed(2));

export function projectOfflinePreview(
  pricing: OfflineFrozenSalePricing,
  expiryDecisions: readonly SaleExpiryLineDecision[],
  mode: OfflineSalesGstMode,
): SalePreviewDto {
  const saleLevelEligibleSubtotal = roundAmount(
    pricing.lines.reduce((sum, line) =>
      line.lineType === 'service' ? sum : sum + line.preTaxAmount - line.itemDiscountAmount, 0),
  );

  const economics = evaluateOfflineSaleEconomics(pricing);
  return {
    expiryDecisions,
    offlineGstMode: mode,
    totalAmount: pricing.totals.grandTotal,
    totalTaxableAmount: roundAmount(
      pricing.lines.reduce((sum, line) => sum + line.taxableAmount, 0),
    ),
    totalTaxAmount: pricing.totals.totalTax,
    totalDiscountAmount: pricing.totals.totalDiscount,
    saleLevelEligibleSubtotal,
    configuredSaleRule: null,
    lines: pricing.lines.map((line, index) => {
      const { maxFlat: maxAllowedItemDiscountFlat, maxPercent: maxAllowedItemDiscountPercent } =
        discountCeilingFromPaise(
          discountCapacityPaise(line.preTaxAmount, line.quantity, line.costPrice),
          toScaled(line.preTaxAmount, MONEY_SCALE),
        );

      return {
        economics: economics.lines[index],
        itemId: line.itemId,
        barcode: line.barcode,
        itemName: line.itemName,
        inventoryBatchId: line.inventoryBatchId,
        batchNumber: line.batchNumber,
        quantity: line.quantity,
        costPrice: line.costPrice,
        salesPrice: line.salesPrice,
        mrp: line.mrp,
        taxRatePercent: line.taxRatePercent,
        isPriceIncludingTax: line.taxIncluded,
        preTaxAmountBeforeDiscount: line.preTaxAmount,
        itemDiscountAmount: line.itemDiscountAmount,
        saleDiscountAmount: line.saleDiscountAmount,
        taxableAmount: line.taxableAmount,
        taxAmount: line.taxAmount,
        lineTotalAmount: line.lineTotal,
        maxAllowedItemDiscountFlat,
        maxAllowedItemDiscountPercent,
        configuredBatchRuleId: line.configuredRuleId,
        configuredBatchRulePercentage: line.configuredRulePercentage ?? null,
        hasClientPriceMismatch: false,
        clientLineKey: line.clientLineId,
        lineType: line.lineType === 'service' ? 'Service' : 'Goods',
      };
    }),
    infos: [],
    warnings: [],
  };
}
