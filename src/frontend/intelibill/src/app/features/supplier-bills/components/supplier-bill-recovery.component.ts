import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

@Component({
  selector: 'app-supplier-bill-recovery',
  imports: [IbButtonDirective, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex flex-wrap gap-2">
      <button ibButton type="button" variant="secondary" [disabled]="busy()" (click)="recover.emit('check')">
        {{ 'supplierBills.actions.check' | transloco }}
      </button>
      <button ibButton type="button" variant="secondary" [disabled]="busy()" (click)="recover.emit('retry')">
        {{ 'supplierBills.actions.retryWrite' | transloco }}
      </button>
    </div>
  `,
})
export class SupplierBillRecoveryComponent {
  readonly busy = input(false);
  readonly recover = output<'check' | 'retry'>();
}
