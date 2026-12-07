import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { SupplierBillListItem } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { ineligibilityReasons, type CaseAction, type CaseActionRequest, type CaseDetail, type Ineligibility } from './gstr2b.models';

@Component({
  selector: 'app-gstr2b-action',
  imports: [FormsModule, IbButtonDirective, TranslocoPipe],
  templateUrl: './gstr2b-action.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Gstr2bActionComponent {
  readonly detail = input.required<CaseDetail>();
  readonly disabled = input(false);
  readonly candidates = input<readonly SupplierBillListItem[]>([]);
  readonly candidatesBusy = input(false);
  readonly hasMoreBills = input(false);
  readonly billsError = input('');
  readonly bookedBillId = input('');
  readonly submitted = output<CaseActionRequest>();
  readonly findBills = output<void>();
  readonly moreBills = output<void>();
  readonly startBooking = output<void>();
  protected readonly selected = signal<CaseAction | ''>('');
  protected readonly reason = signal('');
  protected readonly ineligibility = signal<Ineligibility | ''>('');
  protected readonly selectedBill = signal('');
  protected readonly selectedLine = signal('');
  protected readonly reasons = ineligibilityReasons;
  protected readonly action = computed(() => {
    const action = this.selected() || (this.bookedBillId() ? 'BookNewBill' : '');
    return action && this.detail().availableActions.includes(action) ? action : '';
  });
  protected readonly bookingNeeded = computed(() => this.action() === 'BookNewBill' && !this.bookedBillId());
  protected readonly link = computed(() => this.action() === 'LinkToBill');
  protected readonly choosePortal = computed(() => this.link()
    && (this.detail().outcome === 'OnlyInBooks' || this.detail().outcome === 'DuplicateIn2B'));
  protected readonly chooseBill = computed(() => this.link() && !this.detail().supplierBillId);

  protected readonly canSubmit = computed(() => {
    if (this.disabled() || !this.action()) return false;
    if (this.bookingNeeded()) return true;
    if (!this.reason().trim()) return false;
    if (this.chooseBill() && !this.selectedBill()) return false;
    if (this.choosePortal() && !this.selectedLine()) return false;
    return this.action() !== 'MarkIneligible' || !!this.ineligibility();
  });

  protected select(action: CaseAction | ''): void {
    this.selected.set(action);
    if (action === 'LinkToBill' && !this.detail().supplierBillId) this.findBills.emit();
  }

  protected submit(): void {
    const action = this.action();
    const detail = this.detail();
    if (!this.canSubmit() || !action) return;
    if (this.bookingNeeded()) {
      this.startBooking.emit();
      return;
    }

    const reason = this.reason().trim();
    if (!reason) return;
    const supplierBillId = action === 'BookNewBill' ? this.bookedBillId() : this.selectedBill() || detail.supplierBillId;
    const ineligibilityReason = this.ineligibility();
    this.submitted.emit({
      action,
      expectedVersion: detail.version,
      reason,
      ...(action === 'MarkIneligible' && ineligibilityReason ? { ineligibilityReason } : {}),
      ...(supplierBillId && (action === 'BookNewBill' || action === 'LinkToBill') ? { supplierBillId } : {}),
      ...(this.choosePortal() && this.selectedLine() ? { gstr2bLineId: this.selectedLine() } : {}),
    });
  }
}
