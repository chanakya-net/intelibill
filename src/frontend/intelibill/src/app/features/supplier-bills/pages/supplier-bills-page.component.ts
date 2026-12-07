import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import type { SupplierBillQuery } from '@intelibill/api';
import {
  IbButtonDirective,
  IbCardComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbTagComponent,
  type IbKpiItem,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideChevronLeft,
  LucideChevronRight,
  LucideFileText,
  LucidePlus,
  LucideRefreshCw,
  LucideUndo2,
} from '@lucide/angular';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import {
  SUPPLIER_BILL_DOCUMENT_TYPES,
  SUPPLIER_BILL_STATUSES,
} from '../services/supplier-bill-entry';
import { SupplierBillFacade } from '../state/supplier-bill.facade';

@Component({
  selector: 'app-supplier-bills-page',
  standalone: true,
  imports: [
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbCardComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideChevronLeft,
    LucideChevronRight,
    LucidePlus,
    LucideRefreshCw,
    LucideUndo2,
    LocaleBusinessDatePipe,
    LocaleMoneyPipe,
    PageSkeletonComponent,
  ],
  templateUrl: './supplier-bills-page.component.html',
  styleUrl: './supplier-bills-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillsPageComponent {
  private readonly context = inject(ShopContextService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  private readonly localization = inject(LocalizationService);
  protected readonly facade = inject(SupplierBillFacade);

  private readonly params = toSignal(this.route.queryParamMap);
  private readonly previousCursors = signal<readonly (string | undefined)[]>([]);
  private readonly language = this.localization.currentLanguage;

  protected readonly emptyIcon = LucideFileText.icon;
  protected readonly list = this.facade.list;
  protected readonly suppliers = computed(() => this.facade.suppliers().value ?? []);
  protected readonly query = computed(() => this.list().query ?? {});
  protected readonly items = computed(() => this.list().value?.items ?? []);
  protected readonly types = SUPPLIER_BILL_DOCUMENT_TYPES;
  protected readonly statuses = SUPPLIER_BILL_STATUSES;
  protected readonly hasPrevious = computed(() => this.previousCursors().length > 0);
  protected readonly currentPage = computed(() => this.previousCursors().length + 1);

  protected readonly dateInvalid = computed(() => {
    const { fromDate, toDate } = this.query();
    return !!fromDate && !!toDate && fromDate > toDate;
  });

  protected readonly hasActiveFilters = computed(() => {
    const q = this.query();
    return Boolean(q.supplierId || q.documentType || q.status || q.fromDate || q.toDate);
  });

  protected readonly newBillQuery = computed(() => ({
    supplierId: this.query().supplierId || null,
  }));

  protected readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    const locale = this.language();
    const bills = this.items();
    const recordedBills = bills.filter((bill) => bill.status === 'Recorded');
    const voidedCount = bills.length - recordedBills.length;
    const recordedTotal = recordedBills.reduce((sum, bill) => sum + bill.documentTotal, 0);
    const countFmt = new Intl.NumberFormat(locale);
    const moneyFmt = new Intl.NumberFormat(locale, {
      style: 'currency',
      currency: 'INR',
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });

    return [
      {
        id: 'displayed',
        label: this.transloco.translate('supplierBills.list.displayedBills'),
        value: countFmt.format(bills.length),
        tone: 'primary',
      },
      {
        id: 'recorded',
        label: this.transloco.translate('supplierBills.status.Recorded'),
        value: countFmt.format(recordedBills.length),
        tone: 'success',
      },
      {
        id: 'voided',
        label: this.transloco.translate('supplierBills.status.Voided'),
        value: countFmt.format(voidedCount),
        tone: 'neutral',
      },
      {
        id: 'recordedTotal',
        label: this.transloco.translate('supplierBills.list.recordedTotal'),
        value: moneyFmt.format(recordedTotal),
        tone: 'neutral',
      },
    ];
  });

  constructor() {
    effect(() => {
      const scope = this.context.scope();
      const supplierId = this.params()?.get('supplierId') || undefined;
      if (!scope?.shopId) {
        return;
      }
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

  protected clearFilters(): void {
    this.previousCursors.set([]);
    this.facade.load({ kind: 'list', query: {} });
  }

  protected reload(): void {
    this.facade.load({ kind: 'list', query: this.query() });
  }

  protected openBill(id: string): void {
    void this.router.navigate(['/supplier-bills', id]);
  }

  protected next(): void {
    const cursor = this.list().value?.nextCursor;
    if (!cursor || this.list().busy) {
      return;
    }

    this.previousCursors.update((stack) => [...stack, this.query().cursor]);
    this.facade.load({ kind: 'list', query: { ...this.query(), cursor } });
  }

  protected previous(): void {
    if (!this.hasPrevious() || this.list().busy) {
      return;
    }

    const cursor = this.previousCursors().at(-1);
    this.previousCursors.update((stack) => stack.slice(0, -1));
    this.facade.load({ kind: 'list', query: { ...this.query(), cursor } });
  }
}
