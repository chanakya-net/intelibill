import type { InventoryAdjustmentReason } from '../../services/inventory.models';

type ReasonOption = { readonly label: string; readonly value: InventoryAdjustmentReason };

export function adjustmentReasonOptions(translate: (key: string) => string): {
  Decrease: ReasonOption[];
  Increase: ReasonOption[];
} {
  return {
    Decrease: [
      { label: translate('inventory.adjustmentReason.damaged'), value: 'Damaged' },
      { label: translate('inventory.adjustmentReason.expired'), value: 'Expired' },
      { label: translate('inventory.adjustmentReason.stolen'), value: 'Stolen' },
      { label: translate('inventory.adjustmentReason.missingLost'), value: 'MissingLost' },
      {
        label: translate('inventory.adjustmentReason.stockCountCorrection'),
        value: 'StockCountCorrection',
      },
      { label: translate('inventory.adjustmentReason.otherLoss'), value: 'OtherLoss' },
    ],
    Increase: [
      { label: translate('inventory.adjustmentReason.foundStock'), value: 'FoundStock' },
      {
        label: translate('inventory.adjustmentReason.stockCountCorrection'),
        value: 'StockCountCorrection',
      },
      {
        label: translate('inventory.adjustmentReason.returnRestockCorrection'),
        value: 'ReturnRestockCorrection',
      },
      { label: translate('inventory.adjustmentReason.otherGain'), value: 'OtherGain' },
    ],
  };
}
