import { CurrencyPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ViewChild,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbCardComponent,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideRotateCcw } from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { type PaymentReceiptDetail, CustomerService } from '../../customers/services/customer.service';
import { TillPendingActionsComponent } from '../components/till-pending-actions.component';
import { TillPostingFieldsComponent } from '../components/till-posting-fields.component';

@Component({
  selector: 'app-till-payment-receipt-page',
  standalone: true,
  imports: [
    CurrencyPipe,
    FormsModule,
    IbButtonDirective,
    IbCardComponent,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideRotateCcw,
    RouterLink,
    TillPendingActionsComponent,
    TillPostingFieldsComponent,
    TranslocoPipe,
  ],
  templateUrl: './till-payment-receipt-page.component.html',
  styleUrl: './till-payment-receipt-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillPaymentReceiptPageComponent {
  private readonly api = inject(CustomerService);
  private readonly route = inject(ActivatedRoute);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild(TillPostingFieldsComponent) fields!: TillPostingFieldsComponent;

  readonly receipt = signal<PaymentReceiptDetail | null>(null);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly reversalLocked = signal(false);
  readonly owner = computed(
    () =>
      this.auth
        .session()
        ?.shops.find((x) => x.shopId === this.auth.session()?.activeShopId)
        ?.role.toLowerCase() === 'owner',
  );

  reason = '';
  private readonly operationKey = crypto.randomUUID();

  constructor() {
    this.load();
  }

  load(): void {
    const id = this.route.snapshot.paramMap.get('receiptId');
    if (id) {
      this.api
        .getPaymentReceipt(id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (r) => this.receipt.set(r),
          error: () => this.error.set('tills.loadError'),
        });
    }
  }

  reverse(): void {
    const r = this.receipt();
    if (this.reversalLocked() || !r || !this.owner() || this.reason.trim().length < 3) {
      return;
    }
    let evidence: Record<string, unknown>;
    try {
      evidence = this.fields.fields(r.amount);
    } catch {
      this.error.set('tills.evidenceRequired');
      return;
    }
    this.busy.set(true);
    this.api
      .reversePayment(r.receiptId, {
        reason: this.reason.trim(),
        operationKey: this.operationKey,
        ...evidence,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.load();
        },
        error: () => {
          this.busy.set(false);
          this.error.set('tills.unknown');
        },
      });
  }
}
