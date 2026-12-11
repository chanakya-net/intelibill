import type { HttpErrorResponse } from '@angular/common/http';
import type { ElementRef } from '@angular/core';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowLeft, LucidePlus, LucideRefreshCw, LucideSearch } from '@lucide/angular';
import { finalize } from 'rxjs';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent, type WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../auth/admin-session.service';
import {
  AdminCapabilitiesApi,
  type AdminAccessReason,
  type AdminGrant,
  type AdministratorAccess,
  adminGrants,
  manageAdminAccess,
} from './admin-capabilities-api.service';

const knownRefusalCodes = new Set([
  'Admin.LastRecoverableOwner',
  'Admin.OwnerRequiresMfa',
  'Admin.CapabilityUpdateInvalid',
]);

const governanceTabSpecs = [
  { id: 'adminUsers', grant: manageAdminAccess, route: '/admin-users' },
  { id: 'invitations', grant: 'admin.invitations.manage', route: '/admin-users/invite' },
  { id: 'recovery', grant: 'admin.recovery.review', route: '/security/recovery' },
  { id: 'audit', grant: 'admin.audit.identity.read', route: '/audit' },
  { id: 'sessions', grant: null, route: '/security/sessions' },
] as const;

@Component({
  selector: 'adm-admin-capabilities-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    LucideArrowLeft,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    RouterLink,
    TranslocoPipe,
    WorkspaceHeaderComponent,
    WorkspaceTabsComponent,
  ],
  templateUrl: './admin-capabilities-page.component.html',
  styleUrl: './admin-capabilities-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminCapabilitiesPageComponent {
  private readonly api = inject(AdminCapabilitiesApi);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroy = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly adminFilter = viewChild<ElementRef<HTMLInputElement>>('adminFilter');
  private readonly backToAdministratorsButton = viewChild<ElementRef<HTMLButtonElement>>('backToAdministratorsButton');
  private readonly cursors = signal<(string | null)[]>([null]);
  private readonly loadedTranslations = toSignal(this.transloco.selectTranslation());

  protected readonly access = computed(() => this.session.capabilities().includes(manageAdminAccess));
  protected readonly canInvite = computed(() => this.session.capabilities().includes('admin.invitations.manage'));
  protected readonly notice = this.session.notice;
  protected readonly grantKeys = Object.keys(adminGrants) as readonly AdminGrant[];
  protected readonly rows = signal<readonly AdministratorAccess[]>([]);
  protected readonly searchQuery = signal('');
  protected readonly selected = signal<AdministratorAccess | null>(null);
  protected readonly selectedList = computed(() => {
    const current = this.selected();
    return current ? [current] : [];
  });
  protected readonly filteredRows = computed(() => {
    const query = this.searchQuery().trim().toLowerCase();
    const all = this.rows();
    if (!query) {
      return all;
    }
    return all.filter((row) => row.email.toLowerCase().includes(query));
  });
  protected readonly busy = signal(false);
  protected readonly errorKey = signal('');
  protected readonly savedKey = signal('');
  protected readonly reloadRequired = signal(false);
  protected readonly reauthenticate = signal(false);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly hasPrevious = computed(() => this.cursors().length > 1);

  protected readonly governanceTabs = computed<readonly WorkspaceTabItem[]>(() => {
    if (!this.loadedTranslations()) {
      return [];
    }
    const caps = this.session.capabilities();
    return governanceTabSpecs
      .filter((tab) => !tab.grant || caps.includes(tab.grant))
      .map((tab) => ({
        id: tab.id,
        label: this.transloco.translate(`governance.tabs.${tab.id}`),
        route: tab.route,
        exact: true,
      }));
  });

  constructor() {
    effect(() => {
      if (this.access()) {
        untracked(() => this.load(null));
      } else {
        this.selected.set(null);
        this.rows.set([]);
      }
    });
  }

  protected onSearch(event: Event): void {
    const input = event.target as HTMLInputElement | null;
    this.searchQuery.set(input?.value ?? '');
  }

  protected select(id: string): void {
    if (this.busy() || this.reloadRequired() || this.reauthenticate()) {
      return;
    }
    this.selected.set(this.rows().find((row) => row.id === id) ?? null);
    this.errorKey.set('');
    this.savedKey.set('');
    afterNextRender(() => {
      const back = this.backToAdministratorsButton()?.nativeElement;
      if (back?.getClientRects().length) {
        back.focus();
      }
    }, { injector: this.injector });
  }

  protected backToAdministrators(): void {
    this.selected.set(null);
    afterNextRender(() => this.adminFilter()?.nativeElement.focus(), { injector: this.injector });
  }

  protected reload(): void {
    this.load(this.cursors().at(-1) ?? null);
  }

  protected next(): void {
    const cursor = this.nextCursor();
    if (!cursor || this.busy()) {
      return;
    }
    this.cursors.update((items) => [...items, cursor]);
    this.load(cursor);
  }

  protected previous(): void {
    if (!this.hasPrevious() || this.busy()) {
      return;
    }
    this.cursors.update((items) => items.slice(0, -1));
    this.reload();
  }

  protected reconfirm(): void {
    this.session.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }

  protected submit(event: SubmitEvent, form: HTMLFormElement): void {
    event.preventDefault();
    const selected = this.selected();
    if (
      !this.access()
      || !selected
      || selected.disabled
      || this.busy()
      || this.reloadRequired()
      || this.reauthenticate()
    ) {
      return;
    }
    const data = new FormData(form);
    if (!data.get('reason') || !data.has('confirmed')) {
      return;
    }
    this.busy.set(true);
    this.errorKey.set('');
    this.savedKey.set('');
    this.api
      .update(selected.id, {
        capabilities: data.getAll('grant') as AdminGrant[],
        expectedVersion: selected.version,
        reason: data.get('reason') as AdminAccessReason,
        confirmed: true,
        disable: data.has('disable'),
      })
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (updated) => this.accept(updated, selected),
        error: (error: HttpErrorResponse) => this.refuse(error),
      });
  }

  private load(cursor: string | null): void {
    if (!this.access() || this.busy()) {
      return;
    }
    this.busy.set(true);
    this.errorKey.set('');
    this.savedKey.set('');
    this.selected.set(null);
    this.reloadRequired.set(false);
    this.api
      .list(cursor)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: ({ items, nextCursor }) => {
          this.rows.set(items);
          this.nextCursor.set(nextCursor);
        },
        error: (error: HttpErrorResponse) => {
          this.rows.set([]);
          this.nextCursor.set(null);
          this.refuse(error);
        },
      });
  }

  private accept(updated: AdministratorAccess, prior: AdministratorAccess): void {
    this.rows.update((items) => items.map((row) => (row.id === updated.id ? updated : row)));
    this.selected.set(null);
    this.savedKey.set(updated.disabled ? 'governance.adminAccess.savedDisabled' : 'governance.adminAccess.savedAccess');
    if (updated.isCurrent && updated.version !== prior.version) {
      this.reconfirm();
    }
  }

  private refuse(error: HttpErrorResponse): void {
    const code = problemCode(error.error) ?? '';
    if (code === 'Admin.RecentMfaRequired') {
      this.reauthenticate.set(true);
      this.errorKey.set('governance.adminAccess.errors.Admin.RecentMfaRequired');
      return;
    }
    if (knownRefusalCodes.has(code)) {
      this.errorKey.set(`governance.adminAccess.errors.${code}`);
      return;
    }
    if (error.status === 401 || code === 'Admin.AccessDenied' || (error.status === 403 && !code)) {
      this.selected.set(null);
      this.rows.set([]);
      this.errorKey.set('governance.adminAccess.errors.Admin.AccessDenied');
      this.reconfirm();
      return;
    }
    this.selected.set(null);
    this.reloadRequired.set(true);
    this.errorKey.set(
      code === 'Admin.CapabilityVersionConflict'
        ? 'governance.adminAccess.errors.Admin.CapabilityVersionConflict'
        : 'governance.adminAccess.errors.unknown',
    );
  }
}
