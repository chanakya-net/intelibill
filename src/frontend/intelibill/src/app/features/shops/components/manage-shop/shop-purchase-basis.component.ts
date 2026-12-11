import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { ShopContextService } from '../../../../core/context/shop-context.service';
import { ApiErrorMessageService } from '../../../../core/i18n/api-error-message.service';
import { shopPaymentDate } from '../../../../core/services/payment-settlement-preview.service';
import { type PurchaseBasisSwitch, ShopPurchaseBasisService } from '../../services/shop-purchase-basis.service';

@Component({
  selector: 'app-shop-purchase-basis',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, IbButtonDirective, IbErrorBannerComponent, TranslocoPipe],
  templateUrl: './shop-purchase-basis.component.html',
})
export class ShopPurchaseBasisComponent {
  readonly shopId = input.required<string>();
  readonly canEdit = input(false);
  readonly regular = input(false);
  private readonly context = inject(ShopContextService);
  private readonly service = inject(ShopPurchaseBasisService);
  private readonly messages = inject(ApiErrorMessageService);
  private readonly destroy = inject(DestroyRef);
  private readonly scope = computed(() => {
    const current = this.context.scope();
    return current?.shopId === this.shopId() ? current : undefined;
  });
  readonly data = rxResource({ params: this.scope, stream: ({ params }) => this.service.load(params) });
  readonly status = computed(() => (this.data.hasValue() ? this.data.value() : null));
  readonly confirm = linkedSignal<PurchaseBasisSwitch | null>(() => {
    this.scope();
    return null;
  });
  readonly saving = linkedSignal(() => {
    this.scope();
    return false;
  });
  readonly error = linkedSignal(() => {
    this.scope();
    return '';
  });
  readonly effective = signal(shopPaymentDate());
  readonly costChange = computed(() => this.confirm() === 'inventory-cost-basis-switch');
  readonly canConfirm = computed(
    () => this.canEdit() && !this.saving() && (!this.costChange() || !!this.effective()),
  );

  save(): void {
    const scope = this.scope();
    const type = this.confirm();
    if (!this.canConfirm() || !scope || !type || (this.costChange() && !this.regular())) return;
    this.saving.set(true);
    this.error.set('');
    this.service
      .switch(scope, type, this.effective())
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          if (this.scope() !== scope) return;
          this.saving.set(false);
          this.confirm.set(null);
          this.data.reload();
        },
        error: (error: unknown) => {
          if (this.scope() !== scope) return;
          this.saving.set(false);
          this.error.set(this.messages.resolve(error, { fallbackKey: 'purchaseGst.failed' }).messageKey);
        },
      });
  }
}
