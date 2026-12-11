import { canIncreaseCartLine, type CartItem, type ServiceCartLine } from './cart-quantity';

/** Price calculations use the item snapshots held on each line. */
export abstract class CartPricing {
  hasTax(item: CartItem): boolean {
    return item.taxRatePercent > 0;
  }

  canIncreaseCartItem(item: CartItem): boolean {
    return canIncreaseCartLine(item);
  }

  getLineSubtotal(item: CartItem): number {
    return this.getUnitSubtotal(item) * item.quantity;
  }

  getLineTaxAmount(item: CartItem): number {
    return this.getUnitTaxAmount(item) * item.quantity;
  }

  getLineTotal(item: CartItem): number {
    return this.getUnitFinalPrice(item) * item.quantity;
  }

  getServiceLineSubtotal(item: ServiceCartLine): number {
    return this.getServiceUnitSubtotal(item) * item.quantity;
  }

  getServiceLineTaxAmount(item: ServiceCartLine): number {
    return this.getServiceUnitTaxAmount(item) * item.quantity;
  }

  getServiceLineTotal(item: ServiceCartLine): number {
    return this.getServiceUnitFinalPrice(item) * item.quantity;
  }

  getUnitSubtotal(item: CartItem): number {
    return this.getUnitSubtotalFrom(item.salesPrice, item.taxRatePercent, item.taxIncluded);
  }

  getUnitTaxAmount(item: CartItem): number {
    return this.getUnitTaxAmountFrom(item.salesPrice, item.taxRatePercent, item.taxIncluded);
  }

  getUnitFinalPrice(item: CartItem): number {
    return this.getUnitFinalPriceFrom(item.salesPrice, item.taxRatePercent, item.taxIncluded);
  }

  getServiceUnitSubtotal(item: ServiceCartLine): number {
    return this.getUnitSubtotalFrom(item.unitPrice, item.taxRatePercent, item.taxIncluded);
  }

  getServiceUnitTaxAmount(item: ServiceCartLine): number {
    return this.getUnitTaxAmountFrom(item.unitPrice, item.taxRatePercent, item.taxIncluded);
  }

  getServiceUnitFinalPrice(item: ServiceCartLine): number {
    return this.getUnitFinalPriceFrom(item.unitPrice, item.taxRatePercent, item.taxIncluded);
  }

  private getUnitSubtotalFrom(price: number, taxRatePercent: number, taxIncluded: boolean): number {
    if (taxRatePercent <= 0) {
      return price;
    }

    if (!taxIncluded) {
      return price;
    }

    return price / (1 + taxRatePercent / 100);
  }

  private getUnitTaxAmountFrom(price: number, taxRatePercent: number, taxIncluded: boolean): number {
    if (taxRatePercent <= 0) {
      return 0;
    }

    const basePrice = this.getUnitSubtotalFrom(price, taxRatePercent, taxIncluded);
    return (basePrice * taxRatePercent) / 100;
  }

  private getUnitFinalPriceFrom(price: number, taxRatePercent: number, taxIncluded: boolean): number {
    if (taxRatePercent <= 0) {
      return price;
    }

    if (taxIncluded) {
      return price;
    }

    return price + this.getUnitTaxAmountFrom(price, taxRatePercent, taxIncluded);
  }
}
