import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbCardComponent,
  IbDialogComponent,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft } from '@lucide/angular';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { gstStateName } from '../../../shared/gst/gst-state-codes';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { SupplierBillRecoveryComponent } from '../components/supplier-bill-recovery.component';
import { SupplierBillTaxSummaryComponent } from '../components/supplier-bill-tax-summary.component';
import { SupplierBillWriteSession } from '../services/supplier-bill-write.service';
import { SupplierBillFacade } from '../state/supplier-bill.facade';

@Component({
  selector: 'app-supplier-bill-detail-page',
  imports: [
    FormsModule, RouterLink, TranslocoPipe, IbButtonDirective, IbCardComponent, IbDialogComponent, IbErrorBannerComponent,
    IbPageHeaderComponent, IbTagComponent, LucideArrowLeft, LocaleBusinessDatePipe, LocaleInstantPipe, LocaleMoneyPipe,
    PageSkeletonComponent, SupplierBillTaxSummaryComponent, SupplierBillRecoveryComponent,
  ],
  providers: [SupplierBillWriteSession],
  templateUrl: './supplier-bill-detail-page.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillDetailPageComponent {
  private readonly context = inject(ShopContextService);
  private readonly route = inject(ActivatedRoute);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly params = toSignal(this.route.paramMap);
  protected readonly facade = inject(SupplierBillFacade);
  protected readonly writes = inject(SupplierBillWriteSession);
  private readonly billId = computed(() => this.params()?.get('billId') ?? '');
  private readonly view = computed(() => `${this.context.scope()?.epoch}/${this.billId()}`);
  private readonly dialogView = signal('');

  protected readonly detail = computed(() => {
    const state = this.facade.detail();
    return state.query === this.billId() ? state : null;
  });
  protected readonly bill = computed(() => this.detail()?.value ?? null);
  protected readonly placeOfSupply = computed(() => gstStateName(this.bill()?.placeOfSupplyStateCode));
  protected readonly canVoid = computed(() => this.permissions.isOwnerOfActiveShop() && this.bill()?.status === 'Recorded');
  protected readonly voidOpen = computed(() => this.dialogView() === this.view());
  protected readonly reason = signal('');
  protected readonly reasonValid = computed(() => {
    const length = this.reason().trim().length;
    return length >= 3 && length <= 255;
  });
  protected readonly pending = computed(() => !!this.writes.pending()?.pending);

  constructor() {
    effect(() => {
      const scope = this.context.scope();
      const billId = this.billId();
      if (!scope?.shopId || !billId) return;
      untracked(() => {
        this.reload();
        if (this.permissions.isOwnerOfActiveShop()) void this.writes.open(scope, billId);
      });
    });
  }

  protected reload(): void {
    this.facade.load({ kind: 'detail', query: this.billId() });
  }

  protected openVoid(): void {
    this.reason.set('');
    this.dialogView.set(this.view());
  }

  protected closeVoid(): void {
    if (!this.writes.busy()) this.dialogView.set('');
  }

  protected async voidBill(): Promise<void> {
    if (!this.canVoid() || !this.reasonValid()) return;

    const result = await this.writes.voidBill(this.billId(), this.reason().trim());
    if (result) {
      this.closeVoid();
      this.reload();
    }
  }

  protected async recover(action: 'check' | 'retry'): Promise<void> {
    const result = await this.writes.recover(action);
    if (result) {
      this.closeVoid();
      this.reload();
    }
  }
}
