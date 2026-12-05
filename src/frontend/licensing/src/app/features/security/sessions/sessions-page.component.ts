import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import type { Subscription } from 'rxjs';
import { WorkspaceHeaderComponent } from '../../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent, type WorkspaceTabItem } from '../../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../../auth/admin-session.service';
import {
  AdminDeviceSessionsApi,
  type AdminDevicePage,
  type AdminDeviceSession,
  type RevokeReason,
} from './admin-device-sessions-api.service';

const governanceTabSpecs = [
  { id: 'adminUsers', grant: 'admin.access.manage', route: '/admin-users' },
  { id: 'invitations', grant: 'admin.invitations.manage', route: '/admin-users/invite' },
  { id: 'recovery', grant: 'admin.recovery.review', route: '/security/recovery' },
  { id: 'audit', grant: 'admin.audit.identity.read', route: '/audit' },
  { id: 'sessions', grant: null, route: '/security/sessions' },
] as const;

@Component({
  selector: 'adm-sessions-page',
  standalone: true,
  imports: [
    DatePipe,
    IbButtonDirective,
    LucideRefreshCw,
    RouterLink,
    TranslocoPipe,
    WorkspaceHeaderComponent,
    WorkspaceTabsComponent,
  ],
  templateUrl: './sessions-page.component.html',
  styleUrl: './sessions-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SessionsPageComponent {
  protected readonly session = inject(AdminSessionService);
  private readonly api = inject(AdminDeviceSessionsApi);
  private readonly transloco = inject(TranslocoService);
  private readonly destroy = inject(DestroyRef);
  private readonly loadedTranslations = toSignal(this.transloco.selectTranslation());
  private cursors: (string | null)[] = [null];
  private reading?: Subscription;
  private revoking?: Subscription;

  protected readonly index = signal(0);
  protected readonly page = signal<AdminDevicePage | null>(null);
  protected readonly selection = signal<AdminDeviceSession | null>(null);
  protected readonly errorKey = signal('');
  protected readonly reauthenticate = signal(false);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly statusKey = signal('');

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
        purpose: this.transloco.translate(`governance.tabPurpose.${tab.id}`),
        route: tab.route,
        exact: true,
      }));
  });

  constructor() {
    effect(() => {
      const owner = this.session.sessionId();
      untracked(() => {
        this.clear();
        this.statusKey.set('');
        if (owner) {
          this.load(0);
        }
      });
    });
    this.destroy.onDestroy(() => this.clear());
  }

  protected next(): void {
    const cursor = this.page()?.nextCursor;
    if (!cursor) {
      return;
    }
    const index = this.index() + 1;
    this.cursors[index] = cursor;
    this.load(index);
  }

  protected load(index: number): void {
    const owner = this.session.sessionId();
    if (!owner) {
      return;
    }
    this.reading?.unsubscribe();
    this.index.set(index);
    this.selection.set(null);
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.page.set(null);
    this.loading.set(true);
    this.reading = this.api
      .list(this.cursors[index])
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (page) => {
          if (this.session.sessionId() !== owner) {
            return;
          }
          this.page.set(page);
          this.loading.set(false);
        },
        error: () => {
          if (this.session.sessionId() !== owner) {
            return;
          }
          this.loading.set(false);
          this.errorKey.set('governance.sessions.errors.loadFailed');
        },
      });
  }

  protected select(device: AdminDeviceSession): void {
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.statusKey.set('');
    this.selection.set(device);
  }

  protected revoke(event: SubmitEvent, reason: string): void {
    event.preventDefault();
    const owner = this.session.sessionId();
    const target = this.selection();
    if (!owner || !target || this.saving() || target.id === owner || !isRevokeReason(reason)) {
      return;
    }
    this.saving.set(true);
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.revoking = this.api
      .revoke(target.id, reason)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          if (this.session.sessionId() !== owner) {
            return;
          }
          this.saving.set(false);
          this.statusKey.set('governance.sessions.revokedStatus');
          this.cursors = [null];
          this.load(0);
        },
        error: (error: unknown) => {
          if (this.session.sessionId() !== owner) {
            return;
          }
          this.saving.set(false);
          const recentMfa = isRecentMfaError(error);
          this.reauthenticate.set(recentMfa);
          this.errorKey.set(
            recentMfa ? 'governance.sessions.errors.recentMfa' : 'governance.sessions.errors.revokeFailed',
          );
        },
      });
  }

  protected resume(): void {
    this.session.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }

  private clear(): void {
    this.reading?.unsubscribe();
    this.revoking?.unsubscribe();
    this.cursors = [null];
    this.page.set(null);
    this.selection.set(null);
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.loading.set(false);
    this.saving.set(false);
  }
}

function isRevokeReason(reason: string): reason is RevokeReason {
  return reason === 'device-unused' || reason === 'device-unrecognized';
}

function isRecentMfaError(error: unknown): boolean {
  return error instanceof HttpErrorResponse && problemCode(error.error) === 'Admin.RecentMfaRequired';
}
