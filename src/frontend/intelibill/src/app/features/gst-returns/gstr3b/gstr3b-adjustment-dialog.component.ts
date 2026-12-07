import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import type {
  Gstr3bAdjustment, Gstr3bAdjustmentBasis, Gstr3bAdjustmentInput, Gstr3bAmounts, Gstr3bRcmDocument, Gstr3bRow,
} from './gstr3b.models';

export type Gstr3bAdjustmentSubmit =
  | { kind: 'record'; operationId: string; adjustment: Gstr3bAdjustmentInput }
  | { kind: 'reverse'; operationId: string; id: string; reason: string };

const INITIAL_AMOUNTS = { taxableValue: null, igst: null, cgst: null, sgst: null, cess: null };
type AmountKey = keyof typeof INITIAL_AMOUNTS;

@Component({
  selector: 'app-gstr3b-adjustment-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, FormsModule, IbButtonDirective, IbDialogComponent, IbErrorBannerComponent, TranslocoPipe],
  templateUrl: './gstr3b-adjustment-dialog.component.html',
  styleUrl: './gstr3b-adjustment-dialog.component.scss',
})
export class Gstr3bAdjustmentDialogComponent {
  readonly target = input.required<Gstr3bAdjustment | Gstr3bRow>();
  readonly rcmDocuments = input<readonly Gstr3bRcmDocument[]>([]);
  readonly initialAmounts = input<Gstr3bAmounts | null>(null);
  readonly busy = input(false);
  readonly errorKey = input('');
  readonly cancelled = output<void>();
  readonly save = output<Gstr3bAdjustmentSubmit>();

  protected readonly amounts = linkedSignal<Record<AmountKey, number | null>>(() => this.initialAmounts() ?? INITIAL_AMOUNTS);
  protected readonly keys = ['taxableValue', 'igst', 'cgst', 'sgst', 'cess'] as const;
  protected readonly selectedBasis = signal<Gstr3bAdjustmentBasis | null>(null);
  protected readonly reason = signal('');
  protected readonly documentId = signal('');
  protected readonly offsetReference = signal('');
  protected readonly reversing = computed(() => 'id' in this.target());
  protected readonly rowCode = computed(() => {
    const target = this.target();
    return 'id' in target ? target.row : target.code;
  });
  protected readonly bases = computed(() => {
    const target = this.target();
    return 'id' in target ? [] : target.allowedBases;
  });
  protected readonly basis = computed(() => this.selectedBasis() ?? this.bases()[0] ?? null);
  protected readonly canSubmit = computed(() => {
    const reason = this.reason().trim();
    if (this.busy() || !reason || reason.length > 500) return false;
    if (this.reversing()) return true;
    if (this.basis() === 'RcmOffset' && !this.validOffset()) return false;
    const { taxableValue, igst, cgst, sgst, cess } = this.amounts();
    const tax = [igst, cgst, sgst, cess].map(value => value ?? 0);
    return this.basis() && validAmount(taxableValue ?? 0) && tax.some(value => value > 0) && tax.every(validAmount);
  });

  private lastAttempt: { fingerprint: string; id: string } | null = null;

  protected changeAmount(key: AmountKey, value: number | null): void {
    this.amounts.update((amounts) => ({ ...amounts, [key]: value }));
  }

  protected submit(): void {
    if (!this.canSubmit()) return;
    const target = this.target();
    const reason = this.reason().trim();
    if ('id' in target) {
      const operationId = this.intentId([target.id, reason]);
      this.save.emit({ kind: 'reverse', id: target.id, operationId, reason });
      return;
    }

    const basis = this.basis();
    if (!basis) return;
    const { taxableValue, igst, cgst, sgst, cess } = this.amounts();
    const adjustment = {
      row: target.code,
      basis,
      reason,
      taxableValue: taxableValue ?? undefined,
      igst: igst ?? 0,
      cgst: cgst ?? 0,
      sgst: sgst ?? 0,
      cess: cess ?? 0,
    };
    const payload = basis === 'RcmOffset'
      ? { ...adjustment, rcmDocumentId: this.documentId(), offsetReference: this.offsetReference().trim() }
      : adjustment;
    this.save.emit({ kind: 'record', operationId: this.intentId(payload), adjustment: payload });
  }

  private validOffset(): boolean {
    const reference = this.offsetReference().trim();
    return reference.length > 0 && reference.length <= 120
      && this.rcmDocuments().some((document) => document.id === this.documentId());
  }

  private intentId(payload: unknown): string {
    const fingerprint = JSON.stringify(payload);
    if (this.lastAttempt?.fingerprint !== fingerprint) this.lastAttempt = { fingerprint, id: crypto.randomUUID() };
    return this.lastAttempt.id;
  }
}

function validAmount(amount: number): boolean {
  const cents = amount * 100;
  return amount >= 0 && amount < 1e14 && Math.abs(cents - Math.round(cents)) < 0.000001;
}
