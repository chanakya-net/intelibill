import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { EMPTY, finalize, switchMap } from 'rxjs';
import { injectAdminLanguage } from '../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent, type WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminInvitationsApi } from './admin-invitations-api.service';

type View = 'loading' | 'form' | 'sent' | 'denied' | 'uncertain';

const knownErrorCodes = new Set([
  'Invitation.InvalidEmail',
  'Invitation.AlreadyAdmin',
  'Invitation.DeliveryUnavailable',
  'Admin.RecentMfaRequired',
  'Admin.AccessDenied',
  'Admin.Throttled',
  'Admin.RequestRejected',
]);

const governanceTabSpecs = [
  { id: 'adminUsers', grant: 'admin.access.manage', route: '/admin-users' },
  { id: 'invitations', grant: 'admin.invitations.manage', route: '/admin-users/invite' },
  { id: 'recovery', grant: 'admin.recovery.review', route: '/security/recovery' },
  { id: 'audit', grant: 'admin.audit.identity.read', route: '/audit' },
  { id: 'sessions', grant: null, route: '/security/sessions' },
] as const;

@Component({
  selector: 'adm-invite-admin-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    RouterLink,
    TranslocoPipe,
    WorkspaceHeaderComponent,
    WorkspaceTabsComponent,
    ZonedInstantComponent,
  ],
  templateUrl: './invite-admin-page.component.html',
  styleUrl: '../form-page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InviteAdminPageComponent {
  private readonly api = inject(AdminInvitationsApi);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroy = inject(DestroyRef);
  private readonly loadedTranslations = toSignal(this.transloco.selectTranslation());
  private requestToken?: string;

  protected readonly language = injectAdminLanguage();
  protected readonly view = signal<View>('loading');
  protected readonly errorKey = signal('');
  protected readonly reauthenticate = signal(false);
  protected readonly busy = signal(false);
  protected readonly sent = signal<{ email: string; expiresAt: string } | null>(null);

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
      const notice = this.session.notice();
      if (notice === 'none') {
        return;
      }
      this.hideForm(notice === 'ended' ? 'denied' : 'uncertain');
    });
    this.api
      .ownerContext()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (context) => this.showForm(context.requestToken),
        error: (error: HttpErrorResponse) => this.deny(error),
      });
  }

  protected recover(): void {
    this.view.set('loading');
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.session
      .check(true)
      .pipe(
        switchMap((outcome) => {
          if (outcome === 'active') {
            return this.api.ownerContext();
          }
          this.hideForm(outcome === 'ended' ? 'denied' : 'uncertain');
          return EMPTY;
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: (context) => this.showForm(context.requestToken),
        error: (error: HttpErrorResponse) => this.deny(error),
      });
  }

  protected submit(event: SubmitEvent, email: HTMLInputElement): void {
    event.preventDefault();
    if (this.busy() || this.session.notice() !== 'none' || !this.requestToken) {
      return;
    }
    const address = email.value.trim();
    this.busy.set(true);
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.api
      .invite(this.requestToken, address)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (invitation) => {
          if (this.session.notice() !== 'none') {
            return;
          }
          email.value = '';
          this.sent.set({ email: address, expiresAt: invitation.expiresAt });
          this.view.set('sent');
        },
        error: (error: HttpErrorResponse) => {
          if (error.status === 401 || this.session.notice() !== 'none') {
            this.deny(error);
            return;
          }
          const code = problemCode(error.error) ?? '';
          this.reauthenticate.set(code === 'Admin.RecentMfaRequired');
          this.errorKey.set(
            knownErrorCodes.has(code)
              ? `governance.invitations.errors.${code}`
              : 'governance.invitations.errors.sendFailed',
          );
        },
      });
  }

  protected inviteAnother(): void {
    this.sent.set(null);
    this.errorKey.set('');
    this.reauthenticate.set(false);
    this.view.set('form');
  }

  private showForm(token?: string): void {
    if (this.session.notice() !== 'none') {
      return;
    }
    this.requestToken = token;
    this.view.set(token ? 'form' : 'denied');
  }

  private hideForm(view: 'denied' | 'uncertain'): void {
    this.requestToken = undefined;
    this.sent.set(null);
    this.reauthenticate.set(false);
    this.view.set(view);
    this.errorKey.set(
      view === 'uncertain'
        ? 'governance.invitations.errors.uncertain'
        : 'governance.invitations.errors.signInRequired',
    );
  }

  private deny(error: HttpErrorResponse): void {
    if (this.session.notice() === 'uncertain' || this.session.notice() === 'expired') {
      this.hideForm('uncertain');
      return;
    }
    this.hideForm('denied');
    if (error.status === 401 || this.session.notice() === 'ended') {
      return;
    }
    const code = problemCode(error.error) ?? '';
    this.reauthenticate.set(code === 'Admin.RecentMfaRequired');
    if (knownErrorCodes.has(code)) {
      this.errorKey.set(`governance.invitations.errors.${code}`);
      return;
    }
    this.errorKey.set(
      error.status === 403
        ? 'governance.invitations.errors.Admin.AccessDenied'
        : 'governance.invitations.errors.unavailable',
    );
  }
}
