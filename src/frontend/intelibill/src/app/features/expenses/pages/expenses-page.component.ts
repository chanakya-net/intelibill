import { ShopContextService } from '../../../core/context/shop-context.service';
import { localizedErrorSignal } from '../../../core/i18n/localized-error-signal';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ViewChild,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  IbSearchDebounce,
  IbButtonDirective,
  IbCardComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbKpiItem,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucidePlus, LucideRefreshCw } from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { LocaleFormattingService } from '../../../core/i18n/locale-formatting.service';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { CorrectExpenseOverlayComponent } from '../components/correct-expense-overlay.component';
import { ExpensesFilterBarComponent } from '../components/expenses-filter-bar.component';
import { ExpensesTableComponent } from '../components/expenses-table.component';
import { RecordExpenseOverlayComponent } from '../components/record-expense-overlay.component';
import {
  type ExpenseDto,
  type ExpenseListItemDto,
  type ExpenseStatusFilter,
  DEFAULT_EXPENSE_QUERY,
} from '../services/expense.service';
import { ExpensesFacade } from '../state/expenses.facade';

@Component({
  selector: 'app-expenses-page',
  standalone: true,
  imports: [
    CorrectExpenseOverlayComponent,
    DefinitionAccessNoticeComponent,
    ExpensesFilterBarComponent,
    ExpensesTableComponent,
    IbButtonDirective,
    IbCardComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucidePlus,
    LucideRefreshCw,
    RecordExpenseOverlayComponent,
    TranslocoPipe,
  ],
  templateUrl: './expenses-page.component.html',
  styleUrl: './expenses-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExpensesPageComponent {
  private readonly authService = inject(AuthService);
  private readonly expensesFacade = inject(ExpensesFacade);
  private readonly formatter = inject(LocaleFormattingService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly search = new IbSearchDebounce();
  private readonly shopContext = inject(ShopContextService);
  readonly access = inject(OperatingAccessHintService);

  @ViewChild(ExpensesFilterBarComponent) private filterBar?: ExpensesFilterBarComponent;

  readonly expenses$ = this.expensesFacade.expenses$;
  readonly loading$ = this.expensesFacade.loading$;
  readonly error$ = this.expensesFacade.error$;
  readonly pagination$ = this.expensesFacade.pagination$;

  readonly expenses = toSignal(this.expenses$, { initialValue: [] as ExpenseListItemDto[] });
  readonly loading = toSignal(this.loading$, { initialValue: false });
  readonly error = toSignal(this.error$, { initialValue: '' });
  readonly pagination = toSignal(this.pagination$, {
    initialValue: { totalCount: 0, currentPage: 1, pageSize: 20 },
  });
  readonly selectedExpense = toSignal(this.expensesFacade.selectedExpense$, {
    initialValue: null as ExpenseDto | null,
  });

  readonly showRecordOverlay = signal(false);
  readonly showCorrectOverlay = signal(false);
  readonly selectedExpenseId = signal<string | null>(null);
  readonly query = toSignal(this.expensesFacade.query$, { initialValue: DEFAULT_EXPENSE_QUERY });
  readonly localizedError =
    localizedErrorSignal(this.expensesFacade.localizedError);
  readonly listError = toSignal(this.expensesFacade.listError$, { initialValue: '' });
  readonly searchValue = linkedSignal(computed(() => this.query().search ?? ''));
  readonly statusFilter = computed(() => this.query().status);

  readonly session = this.authService.session;
  readonly activeShopRole = computed(() => {
    const session = this.session();
    if (!session) {
      return '';
    }
    const activeShop =
      session.shops.find((shop) => shop.shopId === session.activeShopId) ??
      session.shops.find((shop) => shop.isDefault);
    return activeShop?.role ?? '';
  });
  readonly canManageExpenses = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  readonly filteredExpenses = this.expenses;
  readonly totalExpenses = computed(() => this.pagination().totalCount);
  readonly pageAmount = computed(() =>
    this.sumBy(
      this.expenses().filter((expense) => !expense.isVoided),
      (expense) => expense.amount,
    ),
  );
  readonly activeCount = computed(
    () => this.expenses().filter((expense) => !expense.isVoided).length,
  );
  readonly voidedCount = computed(
    () => this.expenses().filter((expense) => expense.isVoided).length,
  );
  readonly filteredRowCount = computed(() => this.filteredExpenses().length);

  readonly kpiItems = computed<readonly IbKpiItem[]>(() => [
    {
      id: 'total',
      label: this.transloco.translate('expenses.summary.totalExpenses'),
      value: String(this.totalExpenses()),
      tone: 'neutral',
    },
    {
      id: 'page-amount',
      label: this.transloco.translate('expenses.summary.pageAmount'),
      value: this.formatter.formatMoney(this.pageAmount()),
      tone: 'primary',
    },
    {
      id: 'active',
      label: this.transloco.translate('expenses.summary.activeCount'),
      value: String(this.activeCount()),
      tone: 'success',
    },
    {
      id: 'voided',
      label: this.transloco.translate('expenses.summary.voidedCount'),
      value: String(this.voidedCount()),
      tone: 'warn',
    },
  ]);

  constructor() {
    this.expensesFacade.loadExpenses();

    this.shortcuts.registerMany(
      [
        {
          id: 'expenses-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('expenses.searchPlaceholder'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => !this.showRecordOverlay() && !this.showCorrectOverlay(),
          run: () => this.filterBar?.focusSearch(),
        },
        {
          id: 'expenses-record',
          keys: 'n',
          displayKeys: ['N'],
          label: this.transloco.translate('expenses.recordExpense'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () =>
            this.canManageExpenses() &&
            !this.access.blockingMessage() &&
            !this.showRecordOverlay() &&
            !this.showCorrectOverlay(),
          run: () => this.openRecordOverlay(),
        },
        {
          id: 'expenses-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('tills.refresh'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => !this.showRecordOverlay() && !this.showCorrectOverlay(),
          run: () => this.onRefresh(),
        },
      ],
      this.destroyRef,
    );
  }

  onRefresh(): void {
    this.expensesFacade.loadExpenses(this.query());
  }

  onSearchValueChange(value: string): void {
    this.searchValue.set(value);
    const epoch = this.shopContext.epoch();
    this.search.schedule(value, () => {
      if (epoch !== this.shopContext.epoch() || this.shopContext.transitioning()) return;
      this.expensesFacade.loadExpenses({ ...this.query(), search: value || undefined, page: 1 });
    });
  }

  onStatusFilterChange(statusFilter: ExpenseStatusFilter): void {
    this.search.cancel();
    this.expensesFacade.loadExpenses({
      ...this.query(),
      search: this.searchValue() || undefined,
      status: statusFilter,
      page: 1,
    });
  }

  onPageChange(page: number): void {
    this.expensesFacade.loadExpenses({ ...this.query(), page });
  }

  onPageSizeChange(pageSize: number): void {
    this.expensesFacade.loadExpenses({ ...this.query(), page: 1, pageSize });
  }

  openRecordOverlay(): void {
    if (this.access.blockingMessage()) {
      return;
    }
    this.expensesFacade.clearError();
    this.expensesFacade.clearMutationStatus();
    this.showRecordOverlay.set(true);
  }

  closeRecordOverlay(): void {
    this.showRecordOverlay.set(false);
  }

  openCorrectOverlay(expenseId: string): void {
    this.expensesFacade.clearError();
    this.expensesFacade.clearMutationStatus();
    this.selectedExpenseId.set(expenseId);
    this.expensesFacade.loadExpenseDetail(expenseId);
    this.showCorrectOverlay.set(true);
  }

  closeCorrectOverlay(): void {
    this.showCorrectOverlay.set(false);
    this.selectedExpenseId.set(null);
    this.expensesFacade.clearExpenseDetail();
  }

  private sumBy<T>(items: readonly T[], selector: (item: T) => number): number {
    return items.reduce((total, item) => total + selector(item), 0);
  }
}
