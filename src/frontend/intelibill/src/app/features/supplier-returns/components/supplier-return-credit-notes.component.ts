import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import type { SupplierReturnCreditNoteInput, SupplierReturnCreditNoteLineInput } from '../services/supplier-return.models';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { creditGroupTotal, type SupplierReturnCreditGroup } from '../services/supplier-return-credit-notes';

@Component({
  selector: 'app-supplier-return-credit-notes',
  imports: [FormsModule, RouterLink, TranslocoPipe, LocaleMoneyPipe],
  templateUrl: './supplier-return-credit-notes.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierReturnCreditNotesComponent {
  readonly groups = input.required<readonly SupplierReturnCreditGroup[]>();
  readonly accepted = input.required<Readonly<Record<string, number>>>();
  readonly changed = output<SupplierReturnCreditNoteInput>();

  protected readonly rows = computed(() => this.groups().map((group) => ({
    ...group,
    total: creditGroupTotal(group, this.accepted()),
  })));

  protected readonly standalone = { standalone: true };

  protected changeLine(note: SupplierReturnCreditNoteInput, lineId: string, patch: Partial<SupplierReturnCreditNoteLineInput>): void {
    this.changed.emit({
      ...note,
      lines: note.lines.map((line) => line.returnLineId === lineId ? { ...line, ...patch } : line),
    });
  }
}
