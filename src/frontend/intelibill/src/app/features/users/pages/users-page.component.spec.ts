import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Store } from '@ngrx/store';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import type { ShopUser } from '../services/user-account.service';
import { UsersActions } from '../state/users.actions';
import {
  selectShopUsers,
  selectUsersErrorMessage,
  selectUsersLastMutationSucceeded,
  selectUsersLastMutationType,
  selectUsersLoadingShopUsers,
} from '../state/users.selectors';
import { UsersPageComponent } from './users-page.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('UsersPageComponent', () => {
  const shopUsersSignal = signal<ShopUser[]>([
    {
      userId: 'u1',
      firstName: 'Owner',
      lastName: 'User',
      email: 'owner@test.com',
      phoneNumber: '+15551234567',
      role: 'Owner',
      status: 'Active',
      membershipVersion: 0,
      shopIds: ['shop-1'],
    },
  ]);
  const loadingSignal = signal(false);
  const errorSignal = signal('');
  const lastMutationTypeSignal = signal<
    'update-profile' | 'change-password' | 'invite-member' | 'update-membership' | null
  >(null);
  const lastMutationSucceededSignal = signal(false);

  const store = {
    dispatch: vi.fn(),
    selectSignal: vi.fn((selector: unknown) => {
      if (selector === selectShopUsers) {
        return shopUsersSignal;
      }

      if (selector === selectUsersLoadingShopUsers) {
        return loadingSignal;
      }

      if (selector === selectUsersErrorMessage) {
        return errorSignal;
      }

      if (selector === selectUsersLastMutationType) {
        return lastMutationTypeSignal;
      }

      if (selector === selectUsersLastMutationSucceeded) {
        return lastMutationSucceededSignal;
      }

      return signal(null);
    }),
  };

  const defaultSession = {
    accessToken: 'access-token',
    refreshToken: 'refresh-token',
    accessTokenExpiresAt: new Date(Date.now() + 60_000).toISOString(),
    refreshTokenExpiresAt: new Date(Date.now() + 120_000).toISOString(),
    rememberMe: true,
    user: {
      id: 'owner-1',
      email: 'owner@test.com',
      phoneNumber: null,
      firstName: 'Owner',
      lastName: 'One',
    },
    activeShopId: 'shop-1',
    shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null }],
  };
  const sessionSignal = signal(defaultSession);

  const authService = {
    session: sessionSignal,
  };

  beforeEach(() => {
    store.dispatch.mockReset();
    shopUsersSignal.set([
      {
        userId: 'u1',
        firstName: 'Owner',
        lastName: 'User',
        email: 'owner@test.com',
        phoneNumber: '+15551234567',
        role: 'Owner',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-1'],
      },
    ]);
    loadingSignal.set(false);
    errorSignal.set('');
    lastMutationTypeSignal.set(null);
    lastMutationSucceededSignal.set(false);
    sessionSignal.set(defaultSession);
    TestBed.configureTestingModule({
      imports: [UsersPageComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
      providers: [
        { provide: Store, useValue: store },
        { provide: AuthService, useValue: authService },
      ],
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('loads shop users on init', () => {
    TestBed.createComponent(UsersPageComponent);

    expect(store.dispatch).toHaveBeenCalledWith(UsersActions.loadShopUsersRequested());
  });

  it('allows add user only for active owner', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    expect(component.canAddUsers()).toBe(true);

    sessionSignal.set({
      ...sessionSignal(),
      shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Manager', isDefault: true, lastUsedAt: null }],
    });

    expect(component.canAddUsers()).toBe(false);
  });

  it('normalizes staff role label for table display', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    expect(component.getRoleLabel('SalesPerson')).toBe('users.staff');
    expect(component.getRoleLabel('Staff')).toBe('users.staff');
  });

  it('closes the invite overlay once an invitation is sent', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    component.onOpenAddUser();
    expect(component.showAddUserOverlay()).toBe(true);

    lastMutationTypeSignal.set('invite-member');
    lastMutationSucceededSignal.set(true);
    fixture.detectChanges();

    expect(component.showAddUserOverlay()).toBe(false);
    expect(store.dispatch).toHaveBeenCalledWith(UsersActions.clearMutationStatus());
  });

  it('closes the membership overlay once the change is applied', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;
    const targetUser = { ...shopUsersSignal()[0], role: 'Manager' };

    component.onOpenEditUser(targetUser);
    expect(component.showEditUserOverlay()).toBe(true);

    lastMutationTypeSignal.set('update-membership');
    lastMutationSucceededSignal.set(true);
    fixture.detectChanges();

    expect(component.showEditUserOverlay()).toBe(false);
    expect(component.editingUser()).toBeNull();
    expect(store.dispatch).toHaveBeenCalledWith(UsersActions.clearMutationStatus());
  });

  it('drops a refused edit when the owner cancels or opens another member', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;
    const targetUser = { ...shopUsersSignal()[0], role: 'Manager' };

    component.onOpenEditUser(targetUser);
    expect(store.dispatch).toHaveBeenCalledWith(UsersActions.clearMembershipRefusal());
    store.dispatch.mockClear();

    component.onCloseEditUser();
    expect(store.dispatch).toHaveBeenCalledWith(UsersActions.clearMembershipRefusal());
    expect(component.showEditUserOverlay()).toBe(false);
  });

  // Reloading the directory after a shop switch is owned by
  // UsersEffects.reloadShopUsersAfterShopSwitch$; the page must not dispatch a second, competing
  // load when the session changes.
  it('does not reload the directory itself when the active shop changes', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    fixture.detectChanges();
    const loadCount = () =>
      store.dispatch.mock.calls.filter(
        ([action]) => (action as { type: string }).type === UsersActions.loadShopUsersRequested.type,
      ).length;

    expect(loadCount()).toBe(1);

    sessionSignal.set({
      ...sessionSignal(),
      activeShopId: 'shop-2',
      shops: [
        { shopId: 'shop-2', shopName: 'Outlet', role: 'Owner', isDefault: true, lastUsedAt: null },
      ],
    });
    fixture.detectChanges();

    expect(loadCount()).toBe(1);
  });

  it('opens and closes the default store overlay', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    component.onOpenDefaultStore();
    expect(component.showDefaultStoreOverlay()).toBe(true);

    component.onCloseDefaultStore();
    expect(component.showDefaultStoreOverlay()).toBe(false);
  });

  it('returns a mutable table copy so sorting does not mutate store state', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;
    const frozenUsers = Object.freeze([
      Object.freeze({
        userId: 'u2',
        firstName: 'Zara',
        lastName: 'User',
        email: 'zara@test.com',
        phoneNumber: '+15557654321',
        role: 'Manager',
        status: 'Active',
        membershipVersion: 0,
        shopIds: Object.freeze(['shop-2']),
      }),
      Object.freeze({
        userId: 'u1',
        firstName: 'Ayaan',
        lastName: 'User',
        email: 'ayaan@test.com',
        phoneNumber: '+15551234567',
        role: 'Owner',
        status: 'Active',
        membershipVersion: 0,
        shopIds: Object.freeze(['shop-1']),
      }),
    ]);

    shopUsersSignal.set(frozenUsers as unknown as ShopUser[]);

    const tableUsers = component.tableUsers();

    expect(tableUsers).not.toBe(shopUsersSignal());
    expect(() => tableUsers.sort((left, right) => left.firstName.localeCompare(right.firstName))).not.toThrow();
    expect(shopUsersSignal()[0].firstName).toBe('Zara');
    expect(shopUsersSignal()[1].firstName).toBe('Ayaan');
  });

  it('updates table users when shop users state changes', () => {
    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    expect(component.tableUsers().map((user) => user.userId)).toEqual(['u1']);

    shopUsersSignal.set([
      {
        userId: 'u3',
        firstName: 'New',
        lastName: 'Shop',
        email: 'newshop@test.com',
        phoneNumber: '+15559876543',
        role: 'Manager',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-2'],
      },
    ]);
    fixture.detectChanges();

    expect(component.tableUsers().map((user) => user.userId)).toEqual(['u3']);
  });

  it('filters users by search text', () => {
    shopUsersSignal.set([
      {
        userId: 'u1',
        firstName: 'Alice',
        lastName: 'Owner',
        email: 'alice@test.com',
        phoneNumber: '+15551111111',
        role: 'Owner',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-1'],
      },
      {
        userId: 'u2',
        firstName: 'Bob',
        lastName: 'Manager',
        email: 'bob@test.com',
        phoneNumber: '+15552222222',
        role: 'Manager',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-1'],
      },
    ]);

    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    component.searchValue.set('bob');
    fixture.detectChanges();

    expect(component.filteredUsers().map((user) => user.userId)).toEqual(['u2']);
    expect(component.tableUsers().map((user) => user.userId)).toEqual(['u2']);
  });

  it('filters users by role', () => {
    shopUsersSignal.set([
      {
        userId: 'u1',
        firstName: 'Alice',
        lastName: 'Owner',
        email: 'alice@test.com',
        phoneNumber: '+15551111111',
        role: 'Owner',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-1'],
      },
      {
        userId: 'u2',
        firstName: 'Bob',
        lastName: 'Staff',
        email: 'bob@test.com',
        phoneNumber: '+15552222222',
        role: 'SalesPerson',
        status: 'Suspended',
        membershipVersion: 1,
        shopIds: ['shop-1'],
      },
    ]);

    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    component.roleFilter.set('staff');
    fixture.detectChanges();

    expect(component.filteredUsers().map((user) => user.userId)).toEqual(['u2']);
  });

  it('exposes summary counts for the hero and cards', () => {
    shopUsersSignal.set([
      {
        userId: 'u1',
        firstName: 'Alice',
        lastName: 'Owner',
        email: 'alice@test.com',
        phoneNumber: '+15551111111',
        role: 'Owner',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-1'],
      },
      {
        userId: 'u2',
        firstName: 'Bob',
        lastName: 'Manager',
        email: 'bob@test.com',
        phoneNumber: '+15552222222',
        role: 'Manager',
        status: 'Active',
        membershipVersion: 0,
        shopIds: ['shop-1'],
      },
      {
        userId: 'u3',
        firstName: 'Cara',
        lastName: 'Staff',
        email: 'cara@test.com',
        phoneNumber: '+15553333333',
        role: 'Staff',
        status: 'Suspended',
        membershipVersion: 1,
        shopIds: ['shop-1'],
      },
    ]);

    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    expect(component.totalUsers()).toBe(3);
    expect(component.managerCount()).toBe(1);
    expect(component.staffCount()).toBe(1);
    expect(component.activeMemberCount()).toBe(2);
    expect(component.summaryCards().map((card) => card.value)).toEqual([3, 1, 1, 2]);
  });

  it('falls back to verified email for display name and initials when a member has no name yet', () => {
    const namelessMember: ShopUser = {
      userId: 'u-nameless',
      firstName: '',
      lastName: '',
      email: 'new.staff@test.com',
      phoneNumber: null,
      role: 'Staff',
      status: 'Active',
      membershipVersion: 0,
      shopIds: ['shop-1'],
    };
    shopUsersSignal.set([namelessMember]);

    const fixture = TestBed.createComponent(UsersPageComponent);
    const component = fixture.componentInstance;

    expect(component.userDisplayName(namelessMember)).toBe('new.staff@test.com');
    expect(component.userInitials(namelessMember.firstName, namelessMember.lastName, namelessMember.email)).toBe('NE');
  });
});
