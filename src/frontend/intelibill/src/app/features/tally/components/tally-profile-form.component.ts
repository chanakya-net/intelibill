import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronDown, LucideSave } from '@lucide/angular';

import {
  TALLY_INVOICE_MODES,
  TALLY_SALES_LEDGER_MODES,
  TALLY_VOUCHER_TYPES,
  TALLY_WALK_IN_MODES,
  type TallyProfile,
  type TallyProfileUpdate,
} from '../models/tally.models';
import { validTallyName } from '../models/tally-validation';

type ProfileFields = Omit<TallyProfileUpdate, 'version'>;

const BUILT_IN_VOUCHER_TYPES: Readonly<Record<(typeof TALLY_VOUCHER_TYPES)[number], string>> = {
  Sales: 'Sales',
  CreditNote: 'Credit Note',
  Purchase: 'Purchase',
  DebitNote: 'Debit Note',
  Receipt: 'Receipt',
  Payment: 'Payment',
  Contra: 'Contra',
  Journal: 'Journal',
  StockJournal: 'Stock Journal',
};

function profileFields(profile: TallyProfile): ProfileFields {
  const {
    companyName,
    invoiceMode,
    walkInHandling,
    salesLedgerMode,
    defaultGodownName,
    voucherTypeNames,
  } = profile;
  return {
    companyName,
    invoiceMode,
    walkInHandling,
    salesLedgerMode,
    defaultGodownName,
    voucherTypeNames,
  };
}

@Component({
  selector: 'app-tally-profile-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, IbButtonDirective, IbTagComponent, LucideChevronDown, LucideSave, TranslocoPipe],
  templateUrl: './tally-profile-form.component.html',
  styleUrl: './tally-panels.scss',
})
export class TallyProfileFormComponent {
  readonly profile = input.required<TallyProfile>();
  readonly canEdit = input.required<boolean>();
  readonly busy = input.required<boolean>();
  readonly save = output<TallyProfileUpdate>();

  protected readonly invoiceModes = TALLY_INVOICE_MODES;
  protected readonly walkInModes = TALLY_WALK_IN_MODES;
  protected readonly salesLedgerModes = TALLY_SALES_LEDGER_MODES;
  protected readonly voucherTypes = TALLY_VOUCHER_TYPES;
  protected readonly voucherDefaults = BUILT_IN_VOUCHER_TYPES;

  protected readonly fields = computed(() => profileFields(this.profile()), {
    equal: (left, right) => JSON.stringify(left) === JSON.stringify(right),
  });
  protected readonly draft = linkedSignal(this.fields);
  protected readonly disabled = computed(() => !this.canEdit() || this.busy());
  protected readonly dirty = computed(() => JSON.stringify(this.draft()) !== JSON.stringify(this.fields()));

  protected readonly validation = computed(() => {
    const draft = this.draft();
    if (!validTallyName(draft.companyName ?? '') || !validTallyName(draft.defaultGodownName)) {
      return 'tally.errors.profileInvalid';
    }

    const names = this.voucherTypes.map(
      (type) => (draft.voucherTypeNames[type] || this.voucherDefaults[type]).trim() || this.voucherDefaults[type],
    );
    const hasInvalidName = Object.values(draft.voucherTypeNames).some(
      (name) => !!name.trim() && !validTallyName(name),
    );
    if (hasInvalidName) {
      return 'tally.errors.profileInvalid';
    }
    if (new Set(names.map((name) => name.toLowerCase())).size !== names.length) {
      return 'tally.profile.duplicateVoucher';
    }
    return '';
  });

  protected readonly showValidation = computed(() => this.canEdit() && this.dirty() && !!this.validation());
  protected readonly canSave = computed(() => !this.disabled() && this.dirty() && !this.validation());

  protected changeField<K extends keyof ProfileFields>(key: K, value: ProfileFields[K]): void {
    this.draft.update((current) => ({ ...current, [key]: value }));
  }

  protected changeVoucher(type: string, name: string): void {
    this.draft.update((current) => ({
      ...current,
      voucherTypeNames: { ...current.voucherTypeNames, [type]: name },
    }));
  }

  protected submit(): void {
    if (!this.canSave()) {
      return;
    }
    const draft = this.draft();
    const voucherTypeNames = Object.fromEntries(
      Object.entries(draft.voucherTypeNames).map(([type, name]) => [type, name.trim()]),
    );
    this.save.emit({
      ...draft,
      companyName: draft.companyName?.trim() ?? null,
      defaultGodownName: draft.defaultGodownName.trim(),
      voucherTypeNames,
      version: this.profile().version,
    });
  }
}
