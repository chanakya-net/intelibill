import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  PendingTasks,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { finalize, firstValueFrom } from 'rxjs';
import { injectAdminLanguage } from '../../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent, type WorkspaceTabItem } from '../../../core/ui/workspace-tabs.component';
import { AccessAttentionApi, type AccessAttentionItem } from '../../attention/access-attention-api.service';
import { restoreTriggerFocus } from '../../attention/attention-focus';
import { AdminSessionService } from '../admin-session.service';
import { AdminRecoveryApi, type IssuedRecoveryReset, type RecoveryReview } from './admin-recovery-api.service';

const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

type LinkedRecoveryState = 'none' | 'loading' | 'open' | 'resolved' | 'invalid' | 'denied' | 'session' | 'unavailable';

const knownErrorCodes = new Set([
  'Admin.RecoveryReviewInvalid',
  'Admin.RecoveryTargetUnavailable',
  'Admin.LastRecoverableOwner',
  'Admin.RecoverySelfReview',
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

const linkedFocusSelectors = [
  '#linked-recovery-heading',
  '[data-testid="linked-recovery-resolved"]',
  '[data-testid="linked-recovery-retry"]',
  '[data-testid="linked-recovery-denied"]',
  '[data-testid="linked-recovery-session"]',
  '[data-testid="linked-recovery-invalid"]',
] as const;

/**
 * A platform owner resets another administrator's MFA on explicit evidence. The one-use reset code is
 * shown once, for out-of-band handover to the verified person; it never appears in audit history.
 */
@Component({
  selector: 'adm-review-recovery-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    RouterLink,
    TranslocoPipe,
    WorkspaceHeaderComponent,
    WorkspaceTabsComponent,
    ZonedInstantComponent,
  ],
  templateUrl: './review-recovery-page.component.html',
  styleUrl: '../../form-page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReviewRecoveryPageComponent {
  private readonly api = inject(AdminRecoveryApi);
  private readonly attentionApi = inject(AccessAttentionApi, { optional: true });
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly tasks = inject(PendingTasks);
  private readonly destroy = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly loadedTranslations = toSignal(this.transloco.selectTranslation());

  protected readonly language = injectAdminLanguage();
  protected readonly notice = computed(() => this.session.notice?.() ?? 'none');
  private requestToken = '';
  private contextLoading = false;
  private linkGeneration = 0;
  private linkedRecoveryId: string | null = null;

  private readonly queryParams = this.route ? toSignal(this.route.queryParamMap) : signal(null);
  protected readonly canReviewRecovery = computed(
    () => this.session.state() === 'authenticated' && this.session.capabilities().includes('admin.recovery.review'),
  );
  private readonly authority = computed(() =>
    [
      this.session.adminId(),
      this.session.sessionId(),
      this.session.state(),
      this.session.capabilities().join(','),
    ].join('|'),
  );

  protected readonly busy = signal(false);
  protected readonly errorKey = signal<string | null>(null);
  protected readonly issued = signal<(IssuedRecoveryReset & { email: string }) | null>(null);
  protected readonly linkedState = signal<LinkedRecoveryState>('none');
  protected readonly linkedRecovery = signal<AccessAttentionItem | null>(null);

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
    if (this.canReviewRecovery()) {
      this.loadContext();
    }
    // Hide a shown reset code and any linked recovery snapshot as soon as session or grants change.
    effect(() => {
      this.authority();
      const params = this.queryParams();
      untracked(() => {
        if (!this.canReviewRecovery()) {
          this.issued.set(null);
          this.requestToken = '';
          this.errorKey.set(null);
        } else if (!this.requestToken && !this.contextLoading) {
          this.loadContext();
        }

        this.clearLinked();
        const rawRecovery = params?.get('recovery')?.trim().toLowerCase() ?? null;
        if (rawRecovery) {
          this.loadLinkedRecovery(rawRecovery);
        }
      });
    });
    this.destroy.onDestroy(() => this.linkGeneration++);
  }

  protected submit(event: SubmitEvent, form: HTMLFormElement): void {
    event.preventDefault();
    if (!this.canReviewRecovery() || this.busy() || !this.requestToken) {
      return;
    }
    const data = new FormData(form);
    const review = {
      email: String(data.get('email') ?? '').trim(),
      reason: data.get('reason'),
      verification: data.get('verification'),
      evidenceReference: String(data.get('evidenceReference') ?? '').trim(),
      confirmed: data.get('confirmed') === 'on',
    } as RecoveryReview;
    this.busy.set(true);
    this.errorKey.set(null);
    this.api
      .review(this.requestToken, review)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (issued) => {
          form.reset();
          this.issued.set({ ...issued, email: review.email });
        },
        error: (error: HttpErrorResponse) => {
          const code = problemCode(error.error) ?? '';
          this.errorKey.set(
            knownErrorCodes.has(code)
              ? `resolution.recovery.errors.${code}`
              : error.status === 401
                ? 'resolution.common.sessionEnded'
                : 'resolution.recovery.submitFailed',
          );
        },
      });
  }

  protected done(): void {
    this.issued.set(null);
  }

  protected reconfirm(): void {
    this.session.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }

  protected retryLinkedRecovery(trigger?: HTMLElement): void {
    if (!this.linkedRecoveryId) {
      return;
    }
    this.loadLinkedRecovery(this.linkedRecoveryId, trigger);
  }

  private loadContext(): void {
    this.contextLoading = true;
    this.api
      .context()
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => (this.contextLoading = false)),
      )
      .subscribe({
        next: ({ requestToken }) => {
          if (this.canReviewRecovery()) {
            this.requestToken = requestToken;
          }
        },
        error: () => {
          if (this.canReviewRecovery()) {
            this.errorKey.set('resolution.recovery.contextUnavailable');
          }
        },
      });
  }

  private loadLinkedRecovery(recoveryId: string, trigger?: HTMLElement): void {
    if (!uuid.test(recoveryId)) {
      this.linkedState.set('invalid');
      return;
    }
    if (this.session.state() !== 'authenticated') {
      this.linkedState.set('session');
      return;
    }
    if (!this.canReviewRecovery()) {
      this.linkedState.set('denied');
      return;
    }
    if (!this.attentionApi) {
      return;
    }
    this.linkedRecoveryId = recoveryId;
    void this.readLinkedRecovery(recoveryId, this.attentionApi, trigger);
  }

  private async readLinkedRecovery(
    recoveryId: string,
    attentionApi: AccessAttentionApi,
    trigger?: HTMLElement,
  ): Promise<void> {
    const generation = ++this.linkGeneration;
    this.linkedState.set('loading');
    const done = this.tasks.add();
    try {
      const page = await firstValueFrom(attentionApi.readItem('ReviewedRecovery', recoveryId));
      if (generation !== this.linkGeneration) {
        return;
      }
      const found = page.items.find((item) => item.itemId.toLowerCase() === recoveryId) ?? null;
      this.linkedRecovery.set(found);
      this.linkedState.set(found ? 'open' : 'resolved');
      restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, linkedFocusSelectors);
    } catch (error: unknown) {
      if (generation !== this.linkGeneration) {
        return;
      }
      const code = error instanceof HttpErrorResponse ? error.status : 0;
      this.linkedState.set(code === 401 ? 'session' : code === 403 ? 'denied' : 'unavailable');
      restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, linkedFocusSelectors);
    } finally {
      done();
    }
  }

  private clearLinked(): void {
    this.linkGeneration++;
    this.linkedRecoveryId = null;
    this.linkedRecovery.set(null);
    this.linkedState.set('none');
  }
}
