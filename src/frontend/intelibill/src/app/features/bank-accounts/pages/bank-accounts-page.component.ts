import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ViewChild,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import {
  IbButtonDirective,
  IbConfirmService,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowDown,
  LucideArrowUp,
  LucideArrowUpDown,
  LucideLandmark,
  LucidePencil,
  LucidePlus,
  LucideRefreshCw,
  LucideSearch,
  LucideTrash2,
  LucideX,
} from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { ManageBankAccountOverlayComponent } from '../components/manage-bank-account-overlay.component';
import type { BankAccount } from '../services/bank-account.service';
import { BankAccountsFacade } from '../state/bank-accounts.facade';

type BankAccountSortField = 'bankName' | 'accountNumber' | 'accountType' | 'ifscCode' | 'accountHolderName';

@Component({
  selector: 'app-bank-accounts-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowDown,
    LucideArrowUp,
    LucideArrowUpDown,
    LucidePencil,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    LucideTrash2,
    LucideX,
    ManageBankAccountOverlayComponent,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './bank-accounts-page.component.html',
  styleUrl: './bank-accounts-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BankAccountsPageComponent {
  private readonly bankAccountsFacade = inject(BankAccountsFacade);
  private readonly confirmService = inject(IbConfirmService);
  private readonly authService = inject(AuthService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild('searchInput') private searchInput?: ElementRef<HTMLInputElement>;

  readonly bankAccounts = this.bankAccountsFacade.bankAccounts;
  readonly searchValue = signal('');
  readonly sortField = signal<BankAccountSortField>('bankName');
  readonly sortDirection = signal<'asc' | 'desc'>('asc');
  readonly isLoading = this.bankAccountsFacade.isLoading;
  readonly serverError = this.bankAccountsFacade.errorMessage;
  readonly lastMutationSucceeded = this.bankAccountsFacade.lastMutationSucceeded;

  readonly showManageOverlay = signal(false);
  readonly editingAccount = signal<BankAccount | null>(null);
  readonly emptyIcon = LucideLandmark.icon;

  readonly session = this.authService.session;
  readonly activeShopRole = computed(() => {
    const session = this.session();
    if (!session) {
      return '';
    }
    const activeShop =
      session.shops.find((s) => s.shopId === session.activeShopId) ??
      session.shops.find((s) => s.isDefault);
    return activeShop?.role ?? '';
  });
  readonly canManageBankAccounts = computed(() => this.activeShopRole().toLowerCase() === 'owner');

  readonly filteredAccounts = computed(() => {
    const query = this.searchValue().trim().toLowerCase();
    const field = this.sortField();
    const dir = this.sortDirection() === 'asc' ? 1 : -1;
    const rows = this.bankAccounts().filter((account) => {
      if (!query) {
        return true;
      }
      return [
        account.bankName,
        account.accountNumber,
        account.accountType ?? '',
        account.ifscCode ?? '',
        account.accountHolderName ?? '',
      ].some((value) => value.toLowerCase().includes(query));
    });
    return [...rows].sort((left, right) => {
      const a = (left[field] ?? '').toLowerCase();
      const b = (right[field] ?? '').toLowerCase();
      return a.localeCompare(b) * dir;
    });
  });

  constructor() {
    this.bankAccountsFacade.load();

    effect(() => {
      if (this.lastMutationSucceeded() && this.showManageOverlay()) {
        this.onCloseManageOverlay();
      }
    });

    this.shortcuts.registerMany(
      [
        {
          id: 'bank-accounts-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('bankAccounts.searchPlaceholder'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => !this.showManageOverlay(),
          run: () => this.focusSearch(),
        },
        {
          id: 'bank-accounts-add',
          keys: 'n',
          displayKeys: ['N'],
          label: this.transloco.translate('bankAccounts.addAccount'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => this.canManageBankAccounts() && !this.showManageOverlay(),
          run: () => this.onOpenAddAccount(),
        },
        {
          id: 'bank-accounts-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('tills.refresh'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => !this.showManageOverlay(),
          run: () => this.onRefresh(),
        },
      ],
      this.destroyRef,
    );
  }

  onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.searchValue.set(value);
  }

  onClearSearch(): void {
    this.searchValue.set('');
  }

  onRefresh(): void {
    this.bankAccountsFacade.load();
  }

  onToggleSort(field: BankAccountSortField): void {
    if (this.sortField() === field) {
      this.sortDirection.update((current) => (current === 'asc' ? 'desc' : 'asc'));
      return;
    }
    this.sortField.set(field);
    this.sortDirection.set('asc');
  }

  onOpenAddAccount(): void {
    this.editingAccount.set(null);
    this.showManageOverlay.set(true);
  }

  onOpenEditAccount(account: BankAccount): void {
    this.editingAccount.set(account);
    this.showManageOverlay.set(true);
  }

  onCloseManageOverlay(): void {
    this.showManageOverlay.set(false);
    this.editingAccount.set(null);
    this.bankAccountsFacade.clearMutationStatus();
  }

  onDeleteAccount(account: BankAccount): void {
    void this.confirmService
      .confirm({
        title: this.transloco.translate('bankAccounts.deleteAccount'),
        message: this.transloco.translate('bankAccounts.deleteConfirm'),
        confirmLabel: this.transloco.translate('common.remove'),
        cancelLabel: this.transloco.translate('common.cancel'),
        closeLabel: this.transloco.translate('common.close'),
        tone: 'danger',
      })
      .then((confirmed) => {
        if (confirmed) {
          this.bankAccountsFacade.deleteBankAccount(account.id);
        }
      });
  }

  private focusSearch(): void {
    const el = this.searchInput?.nativeElement;
    if (el) {
      el.focus();
      el.select();
    }
  }
}
