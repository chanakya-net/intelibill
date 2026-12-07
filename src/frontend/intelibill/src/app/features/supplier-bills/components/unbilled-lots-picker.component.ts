import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import type { UnbilledReceiptLot } from '@intelibill/api';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';

@Component({
  selector: 'app-unbilled-lots-picker',
  imports: [IbButtonDirective, IbDialogComponent, IbErrorBannerComponent, LocaleBusinessDatePipe, LocaleMoneyPipe, TranslocoPipe],
  templateUrl: './unbilled-lots-picker.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UnbilledLotsPickerComponent {
  readonly lots = input.required<readonly UnbilledReceiptLot[]>();
  readonly filtered = input(false);
  readonly busy = input(false);
  readonly hasMore = input(false);
  readonly error = input('');
  readonly limit = input.required<number>();
  readonly added = output<readonly UnbilledReceiptLot[]>();
  readonly closed = output<void>();
  readonly showAll = output<void>();
  readonly more = output<void>();
  readonly retry = output<void>();

  protected readonly selection = signal<ReadonlySet<string>>(new Set());
  protected readonly pickedLots = computed(() => this.lots().filter((lot) => this.selection().has(lot.receiptValueId)));
  protected readonly full = computed(() => this.pickedLots().length >= this.limit());

  protected changeSelection(id: string, event: Event): void {
    const selected = (event.target as HTMLInputElement).checked;
    this.selection.update((selection) => {
      const next = new Set(selection);
      if (selected) next.add(id);
      else next.delete(id);
      return next;
    });
  }

  protected clearFilter(): void {
    this.selection.set(new Set());
    this.showAll.emit();
  }
}
