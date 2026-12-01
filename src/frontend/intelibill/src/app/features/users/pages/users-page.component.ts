import { DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  IbButtonDirective,
  IbCardComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbKpiItem,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowDown,
  LucideArrowUp,
  LucideArrowUpDown,
  LucidePencil,
  LucideRefreshCw,
  LucideStore,
  LucideUserPlus,
  LucideUsers,
} from '@lucide/angular';
import { Store } from '@ngrx/store';

import { AuthService } from '../../../core/auth/auth.service';
import { RootState } from '../../../core/state/app.state';
import { AddShopUserOverlayComponent } from '../components/add-shop-user-overlay.component';
import { EditShopUserOverlayComponent } from '../components/edit-shop-user-overlay.component';
import { SetDefaultStoreOverlayComponent } from '../components/set-default-store-overlay.component';
import { UserRoleFilter, UsersFilterBarComponent } from '../components/users-filter-bar.component';
import { ShopInvitation, ShopUser } from '../services/user-account.service';
import { UsersActions } from '../state/users.actions';
import {
  selectShopInvitations,
  selectShopUsers,
  selectUsersErrorMessage,
  selectUsersLastMutationSucceeded,
  selectUsersLastMutationType,
  selectUsersLoadingShopUsers,
} from '../state/users.selectors';

type UserSummaryCard = {
  labelKey: string;
  value: number;
  tone: 'amber' | 'sage' | 'terracotta' | 'ink';
};

type UserDirectoryMetric = {
  labelKey: string;
  value: number;
};

type UserSortColumn = 'firstName' | 'phoneNumber' | 'email' | 'role' | 'status';

@Component({
  selector: 'app-users-page',
  standalone: true,
  imports: [
    DecimalPipe,
    IbButtonDirective,
    IbCardComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowDown,
    LucideArrowUp,
    LucideArrowUpDown,
    LucidePencil,
    LucideRefreshCw,
    LucideStore,
    LucideUserPlus,
    AddShopUserOverlayComponent,
    EditShopUserOverlayComponent,
    SetDefaultStoreOverlayComponent,
    UsersFilterBarComponent,
    TranslocoPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './users-page.component.html',
  styleUrl: './users-page.component.scss',
})
export class UsersPageComponent {
  private readonly store = inject(Store<RootState>);
  private readonly authService = inject(AuthService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly activeLang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });
  private readonly filterBar = viewChild(UsersFilterBarComponent);
  private cleanupShortcuts?: () => void;

  readonly emptyUsersIcon = LucideUsers.icon;
  readonly users = this.store.selectSignal(selectShopUsers);
  readonly searchValue = signal('');
  readonly roleFilter = signal<UserRoleFilter>('all');
  readonly sortColumn = signal<UserSortColumn>('firstName');
  readonly sortDirection = signal<'asc' | 'desc'>('asc');

  readonly filteredUsers = computed(() => {
    const q = this.searchValue().toLowerCase().trim();
    const roleFilter = this.roleFilter();

    return this.users().filter((user) => {
      if (roleFilter !== 'all' && this.normalizeRole(user.role) !== roleFilter) {
        return false;
      }
      if (!q) {
        return true;
      }
      return (
        `${user.firstName} ${user.lastName}`.toLowerCase().includes(q) ||
        (user.phoneNumber ?? '').toLowerCase().includes(q) ||
        (user.email ?? '').toLowerCase().includes(q)
      );
    });
  });

  readonly tableUsers = computed(() => {
    const column = this.sortColumn();
    const dir = this.sortDirection() === 'asc' ? 1 : -1;
    return [...this.filteredUsers()].sort((a, b) => {
      const av = this.sortKeyFor(a, column);
      const bv = this.sortKeyFor(b, column);
      return av.localeCompare(bv, undefined, { sensitivity: 'base' }) * dir;
    });
  });

  readonly isLoading = this.store.selectSignal(selectUsersLoadingShopUsers);
  readonly serverError = this.store.selectSignal(selectUsersErrorMessage);
  readonly lastMutationType = this.store.selectSignal(selectUsersLastMutationType);
  readonly lastMutationSucceeded = this.store.selectSignal(selectUsersLastMutationSucceeded);

  readonly showAddUserOverlay = signal(false);
  readonly showEditUserOverlay = signal(false);
  readonly showDefaultStoreOverlay = signal(false);
  readonly editingUser = signal<ShopUser | null>(null);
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
  readonly canAddUsers = computed(() => this.activeShopRole().toLowerCase() === 'owner');
  readonly canEditUsers = computed(() => this.activeShopRole().toLowerCase() === 'owner');
  readonly totalUsers = computed(() => this.users().length);
  readonly managerCount = computed(
    () => this.users().filter((user) => user.role.trim().toLowerCase() === 'manager').length,
  );
  readonly staffCount = computed(
    () =>
      this.users().filter((user) => {
        const role = user.role.trim().toLowerCase();
        return role === 'staff' || role === 'salesperson';
      }).length,
  );
  readonly activeMemberCount = computed(
    () => this.users().filter((user) => this.isActive(user.status)).length,
  );
  readonly invitations = this.store.selectSignal(selectShopInvitations);
  readonly pendingInvitations = computed(() =>
    (this.invitations() ?? []).filter((invitation) => invitation.status === 'Pending'),
  );
  readonly summaryCards = computed<UserSummaryCard[]>(() => [
    { labelKey: 'users.summary.totalUsers', value: this.totalUsers(), tone: 'amber' },
    { labelKey: 'users.summary.managers', value: this.managerCount(), tone: 'sage' },
    { labelKey: 'users.summary.staff', value: this.staffCount(), tone: 'terracotta' },
    { labelKey: 'users.summary.activeMembers', value: this.activeMemberCount(), tone: 'ink' },
  ]);
  readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    this.activeLang();
    return [
      {
        id: 'total',
        label: this.transloco.translate('users.summary.totalUsers'),
        value: `${this.totalUsers()}`,
        tone: 'primary',
      },
      {
        id: 'managers',
        label: this.transloco.translate('users.summary.managers'),
        value: `${this.managerCount()}`,
        tone: 'neutral',
      },
      {
        id: 'staff',
        label: this.transloco.translate('users.summary.staff'),
        value: `${this.staffCount()}`,
        tone: 'neutral',
      },
      {
        id: 'active',
        label: this.transloco.translate('users.summary.activeMembers'),
        value: `${this.activeMemberCount()}`,
        tone: 'success',
      },
    ];
  });
  readonly directoryMetrics = computed<UserDirectoryMetric[]>(() => [
    { labelKey: 'users.summary.totalUsers', value: this.totalUsers() },
    { labelKey: 'users.summary.managers', value: this.managerCount() },
    { labelKey: 'users.summary.activeMembers', value: this.activeMemberCount() },
  ]);

  constructor() {
    this.store.dispatch(UsersActions.loadShopUsersRequested());

    // Only an owner may read the invitation list, so it is requested only when one is signed in.
    effect(() => {
      const shopId = this.session()?.activeShopId;
      if (shopId && this.canAddUsers()) {
        this.store.dispatch(UsersActions.loadInvitationsRequested({ shopId }));
      }
    });

    effect(() => {
      if (!this.lastMutationSucceeded()) {
        return;
      }
      const mutationType = this.lastMutationType();
      if (mutationType === 'invite-member' && this.showAddUserOverlay()) {
        this.showAddUserOverlay.set(false);
        this.store.dispatch(UsersActions.clearMutationStatus());
        return;
      }
      if (mutationType === 'update-membership' && this.showEditUserOverlay()) {
        this.showEditUserOverlay.set(false);
        this.editingUser.set(null);
        this.store.dispatch(UsersActions.loadShopUsersRequested());
        this.store.dispatch(UsersActions.clearMutationStatus());
      }
    });

    effect(() => {
      this.activeLang();
      this.cleanupShortcuts?.();
      const group = this.transloco.translate('shell.shortcutGroups.screen');
      const noModal = () =>
        !this.showAddUserOverlay() && !this.showEditUserOverlay() && !this.showDefaultStoreOverlay();
      this.cleanupShortcuts = this.shortcuts.registerMany([
        {
          id: 'users-focus-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('users.searchPlaceholder'),
          group,
          enabled: noModal,
          run: () => this.filterBar()?.focusSearch(),
        },
        {
          id: 'users-invite-member',
          keys: 'n',
          displayKeys: ['N'],
          label: this.transloco.translate('users.inviteMember'),
          group,
          enabled: () => noModal() && this.canAddUsers(),
          run: () => this.onOpenAddUser(),
        },
        {
          id: 'users-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('shopSetup.refresh'),
          group,
          enabled: () => noModal() && !this.isLoading(),
          run: () => this.onRefresh(),
        },
      ]);
    });
    this.destroyRef.onDestroy(() => this.cleanupShortcuts?.());
  }

  onRefresh(): void {
    this.store.dispatch(UsersActions.loadShopUsersRequested());
    const shopId = this.session()?.activeShopId;
    if (shopId && this.canAddUsers()) {
      this.store.dispatch(UsersActions.loadInvitationsRequested({ shopId }));
    }
  }

  toggleSort(column: UserSortColumn): void {
    if (this.sortColumn() === column) {
      this.sortDirection.update((dir) => (dir === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortColumn.set(column);
      this.sortDirection.set('asc');
    }
  }

  onOpenAddUser(): void {
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
    this.showAddUserOverlay.set(true);
  }

  onCloseAddUser(): void {
    this.showAddUserOverlay.set(false);
  }

  onOpenDefaultStore(): void {
    this.showDefaultStoreOverlay.set(true);
  }

  onCloseDefaultStore(): void {
    this.showDefaultStoreOverlay.set(false);
  }

  onOpenEditUser(user: ShopUser): void {
    if (!this.canEditUsers() || !this.canEditRole(user.role)) {
      return;
    }
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
    this.store.dispatch(UsersActions.clearMembershipRefusal());
    this.editingUser.set(user);
    this.showEditUserOverlay.set(true);
  }

  onCloseEditUser(): void {
    this.store.dispatch(UsersActions.clearMembershipRefusal());
    this.showEditUserOverlay.set(false);
    this.editingUser.set(null);
  }

  userDisplayName(user: ShopUser): string {
    const fullName = `${user.firstName ?? ''} ${user.lastName ?? ''}`.trim();
    return fullName || user.email?.trim() || user.phoneNumber?.trim() || '';
  }

  userInitials(firstName: string, lastName: string, fallback?: string | null): string {
    const f = (firstName ?? '').trim();
    const l = (lastName ?? '').trim();
    if (f && l) {
      return (f[0] + l[0]).toUpperCase();
    }
    if (f) {
      return f.substring(0, 2).toUpperCase();
    }
    const label = (fallback ?? '').trim();
    if (label) {
      return label.substring(0, 2).toUpperCase();
    }
    return '?';
  }

  userAvatarColor(firstName: string, lastName: string, fallback?: string | null): string {
    const colors = ['#c2410c', '#0369a1', '#047857', '#6d28d9', '#be123c', '#b45309', '#0f766e', '#1d4ed8'];
    const name = `${firstName}${lastName}`.trim() || (fallback ?? '').trim();
    let hash = 0;
    for (let i = 0; i < name.length; i++) {
      hash = name.charCodeAt(i) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }

  getRoleLabel(role: string): string {
    const normalized = role.trim().toLowerCase();
    if (normalized === 'salesperson' || normalized === 'staff') {
      return 'users.staff';
    }
    if (normalized === 'manager') {
      return 'users.manager';
    }
    if (normalized === 'owner') {
      return 'users.owner';
    }
    return role;
  }

  roleTone(role: string): IbTagTone {
    const normalized = this.normalizeRole(role);
    if (normalized === 'owner') {
      return 'primary';
    }
    if (normalized === 'manager') {
      return 'info';
    }
    if (normalized === 'staff') {
      return 'warn';
    }
    return 'neutral';
  }

  statusTone(status: string): IbTagTone {
    return this.isActive(status) ? 'success' : 'danger';
  }

  onResendInvitation(invitation: ShopInvitation): void {
    const shopId = this.session()?.activeShopId;
    if (!shopId || !this.canAddUsers()) {
      return;
    }
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(
      UsersActions.inviteMemberRequested({
        shopId,
        payload: {
          email: invitation.email,
          role: invitation.role.trim().toLowerCase() === 'manager' ? 'Manager' : 'Staff',
        },
      }),
    );
  }

  onRevokeInvitation(invitation: ShopInvitation): void {
    const shopId = this.session()?.activeShopId;
    if (!shopId || !this.canAddUsers()) {
      return;
    }
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.revokeInvitationRequested({ shopId, invitationId: invitation.invitationId }));
  }

  statusLabel(status: string): string {
    switch ((status ?? '').trim().toLowerCase()) {
      case 'suspended':
        return 'users.statusSuspended';
      case 'removed':
        return 'users.statusRemoved';
      default:
        return 'users.statusActive';
    }
  }

  statusPillClass(status: string): string {
    return this.isActive(status) ? 'login-pill--enabled' : 'login-pill--disabled';
  }

  isActive(status: string): boolean {
    return (status ?? '').trim().toLowerCase() === 'active';
  }

  canEditRole(role: string): boolean {
    return role.trim().toLowerCase() !== 'owner';
  }

  rolePillClass(role: string): string {
    const normalized = this.normalizeRole(role);
    if (normalized === 'owner') {
      return 'user-role-pill--owner';
    }
    if (normalized === 'manager') {
      return 'user-role-pill--manager';
    }
    if (normalized === 'staff') {
      return 'user-role-pill--staff';
    }
    return 'user-role-pill--default';
  }

  private sortKeyFor(user: ShopUser, column: UserSortColumn): string {
    if (column === 'firstName') {
      return this.userDisplayName(user);
    }
    return String(user[column] ?? '');
  }

  private normalizeRole(role: string): UserRoleFilter | 'unknown' {
    const normalized = role.trim().toLowerCase();
    if (normalized === 'owner') {
      return 'owner';
    }
    if (normalized === 'manager') {
      return 'manager';
    }
    if (normalized === 'staff' || normalized === 'salesperson') {
      return 'staff';
    }
    return 'unknown';
  }
}
