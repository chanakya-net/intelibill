import type { AffectedSaleItem } from '../../../core/i18n/api-error-message.service';
import type { SalesCartDraftItem } from '../../../core/storage/sales-cart-indexeddb.service';
import type { ServiceCartLine } from '../services/sale.models';

/**
 * The cart line a server refusal names. Its line number counts goods first, then services, as every sale request
 * lists them; the cart may have changed since, so the line at that position is used only when its code agrees,
 * and otherwise the first line with the named code.
 */
export function affectedLineKey(
  goods: readonly SalesCartDraftItem[],
  services: readonly ServiceCartLine[],
  affected: AffectedSaleItem,
): string | null {
  const allLines = [...goods, ...services];
  const codeOf = (line: SalesCartDraftItem | ServiceCartLine): string =>
    'barcode' in line ? line.barcode : line.serviceCode;
  const atIndex = allLines[affected.lineNumber - 1];
  if (atIndex && (!affected.barcode || codeOf(atIndex) === affected.barcode)) {
    return atIndex.clientLineKey;
  }
  const byCode = affected.barcode
    ? allLines.find((line) => codeOf(line) === affected.barcode)
    : undefined;
  return byCode?.clientLineKey ?? null;
}
