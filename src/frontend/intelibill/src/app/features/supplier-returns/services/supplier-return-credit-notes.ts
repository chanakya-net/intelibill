import type {
  SupplierReturnCreditNoteInput,
  SupplierReturnCreditNoteLineInput,
  SupplierReturnDebitNoteLine,
  SupplierReturnDetail,
  SupplierReturnLine,
} from './supplier-return.models';

export interface SupplierReturnCreditGroup {
  readonly billId: string;
  readonly billNumber: string | null;
  readonly input: SupplierReturnCreditNoteInput;
  readonly lines: readonly {
    readonly id: string;
    readonly description: string;
    readonly frozen?: SupplierReturnDebitNoteLine;
  }[];
}

export function creditGroups(
  detail: SupplierReturnDetail | null,
  notes: readonly SupplierReturnCreditNoteInput[],
): SupplierReturnCreditGroup[] {
  if (!detail) return [];

  const groups = new Map<string, SupplierReturnLine[]>();
  for (const line of detail.lines) {
    if (!line.currentOriginalBillId) continue;
    const lines = groups.get(line.currentOriginalBillId) ?? [];
    lines.push(line);
    groups.set(line.currentOriginalBillId, lines);
  }
  return [...groups].map(([billId, lines]) => {
    const existing = notes.find((note) => note.originalBillId === billId);
    const original = detail.debitNote?.lines.find((line) => line.originalBillId === billId);

    const rows = lines.map((line) => ({
      id: line.returnLineId,
      description: line.itemName,
      frozen: detail.debitNote?.lines.find((row) => row.returnLineId === line.returnLineId && row.originalBillId === billId),
    }));
    return {
      billId,
      billNumber: original?.originalDocumentNumber ?? null,
      input: {
        originalBillId: billId,
        supplierDocumentNumber: existing?.supplierDocumentNumber ?? '',
        supplierDocumentDate: existing?.supplierDocumentDate ?? '',
        roundOff: existing?.roundOff ?? 0,
        lines: rows.map(({ id, frozen }) =>
          existing?.lines.find((row) => row.returnLineId === id) ?? prefillCreditLine(id, frozen),
        ),
      },
      lines: rows,
    };
  });
}

function prefillCreditLine(
  returnLineId: string,
  frozen: SupplierReturnDebitNoteLine | undefined,
): SupplierReturnCreditNoteLineInput {
  if (!frozen) return { returnLineId, taxableValue: null };
  return {
    returnLineId,
    taxableValue: frozen.taxableValue,
    taxOverride: Math.round((frozen.igst + frozen.cgst + frozen.sgstUtgst) * 100) / 100,
    cess: frozen.cess,
  };
}

export function completeCreditNotes(groups: readonly SupplierReturnCreditGroup[]): boolean {
  return groups.every(({ input }) => input.supplierDocumentNumber.trim() && input.supplierDocumentDate &&
    Math.abs(input.roundOff ?? 0) <= 1 && cents(input.roundOff ?? 0) !== null && input.lines.every((line) =>
      line.taxableValue !== null && validAmount(line.taxableValue) &&
      (line.taxOverride == null || validAmount(line.taxOverride)) &&
      (line.cess == null || validAmount(line.cess)),
    ),
  );
}

function validAmount(value: number): boolean {
  return value >= 0 && cents(value) !== null;
}

/** A lot billed after shipment has no frozen amounts to preview before the server validates it. */
export function creditGroupTotal(group: SupplierReturnCreditGroup, accepted: Readonly<Record<string, number>>) {
  let total = cents(group.input.roundOff ?? 0);
  let credit = 0n;
  for (const [index, line] of group.input.lines.entries()) {
    if (total === null) return null;
    const signed = creditLineAmount(line, group.lines[index]?.frozen);
    const lineCredit = cents(accepted[line.returnLineId]);
    if (signed === null || lineCredit === null) return null;
    total += signed;
    credit += lineCredit;
  }

  return total === null ? null : { expected: Number(total) / 100, matches: total === credit };
}

function creditLineAmount(line: SupplierReturnCreditNoteLineInput, frozen?: SupplierReturnDebitNoteLine): bigint | null {
  if (!frozen || line.taxableValue === null) return null;
  const taxable = cents(line.taxableValue);
  if (taxable === null || frozen.reverseCharge) return taxable;
  const gst = line.taxOverride == null ? applyRate(taxable, frozen.ratePercent) : cents(line.taxOverride);
  const cess = line.cess == null ? applyRate(taxable, frozen.cessRatePercent) : cents(line.cess);
  return gst === null || cess === null ? null : taxable + gst + cess;
}

function applyRate(taxable: bigint, rate: number): bigint | null {
  const rateHundredths = cents(rate);
  return rateHundredths === null ? null : (taxable * rateHundredths + 5_000n) / 10_000n;
}

function cents(value: number): bigint | null {
  const paise = Math.round(value * 100);
  return Number.isSafeInteger(paise) && paise / 100 === value ? BigInt(paise) : null;
}
