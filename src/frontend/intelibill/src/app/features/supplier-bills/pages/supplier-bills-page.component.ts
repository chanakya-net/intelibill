import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import type { SupplierBillQuery } from '@intelibill/api';
import { IbButtonDirective, IbCardComponent, IbErrorBannerComponent, IbPageHeaderComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePlus } from '@lucide/angular';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { SUPPLIER_BILL_DOCUMENT_TYPES, SUPPLIER_BILL_STATUSES } from '../services/supplier-bill-entry';
import { SupplierBillFacade } from '../state/supplier-bill.facade';

@Component({
  selector: 'app-supplier-bills-page',
  imports: [
    FormsModule, RouterLink, TranslocoPipe, IbButtonDirective, IbCardComponent, IbErrorBannerComponent,
    IbPageHeaderComponent, IbTagComponent, LucidePlus, LocaleBusinessDatePipe, LocaleMoneyPipe, PageSkeletonComponent,
  ],
  templateUrl: './supplier-bills-page.component.html',
  styleUrl: './supplier-bills-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillsPageComponent {
  private readonly context = inject(ShopContextService);
  private readonly route = inject(ActivatedRoute);
  protected readonly facade = inject(SupplierBillFacade);
  private readonly params = toSignal(this.route.queryParamMap);
  private readonly previousCursors = signal<readonly (string | undefined)[]>([]);

  protected readonly list = this.facade.list;
  protected readonly suppliers = computed(() => this.facade.suppliers().value ?? []);
  protected readonly query = computed(() => this.list().query ?? {});
  protected readonly types = SUPPLIER_BILL_DOCUMENT_TYPES;
  protected readonly statuses = SUPPLIER_BILL_STATUSES;
  protected readonly hasPrevious = computed(() => this.previousCursors().length > 0);
  protected readonly dateInvalid = computed(() => {
    const { fromDate, toDate } = this.query();
    return !!fromDate && !!toDate && fromDate > toDate;
  });
  protected readonly newBillQuery = computed(() => ({ supplierId: this.query().supplierId || null }));

  constructor() {
    effect(() => {
      const scope = this.context.scope();
      const supplierId = this.params()?.get('supplierId') || undefined;
      if (!scope?.shopId) return;
      untracked(() => {
        this.previousCursors.set([]);
        this.facade.load({ kind: 'suppliers', query: null });
        this.facade.load({ kind: 'list', query: { supplierId } });
      });
    });
  }

  protected changeFilter(patch: SupplierBillQuery): void {
    this.previousCursors.set([]);
    this.facade.load({ kind: 'list', query: { ...this.query(), ...patch, cursor: undefined } });
  }

  protected reload(): void {
    this.facade.load({ kind: 'list', query: this.query() });
  }

  protected next(): void {
    const cursor = this.list().value?.nextCursor;
    if (!cursor || this.list().busy) return;

    this.previousCursors.update((stack) => [...stack, this.query().cursor]);
    this.facade.load({ kind: 'list', query: { ...this.query(), cursor } });
  }

  protected previous(): void {
    if (!this.hasPrevious() || this.list().busy) return;

    const cursor = this.previousCursors().at(-1);
    this.previousCursors.update((stack) => stack.slice(0, -1));
    this.facade.load({ kind: 'list', query: { ...this.query(), cursor } });
  }
}
