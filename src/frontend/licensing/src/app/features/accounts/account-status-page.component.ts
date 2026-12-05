import { injectFinanceUpdates } from '../../core/live/admin-finance-live';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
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
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { IbButtonDirective, IbKbdComponent, IbShortcutRegistryService, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowLeft, LucideArrowRight } from '@lucide/angular';
import { defer, filter, firstValueFrom, retry, throwError, timer, type Subscription } from 'rxjs';
import { injectAdminLanguage } from '../../core/i18n/admin-languages';
import {
  AccountStatusApi,
  type AccountStatus,
  type ProviderClosure,
  basisLabels,
  formatIstExact,
  stateLabels,
  statusReaders,
} from './account-status-api.service';
import { AccountCancellationDetailComponent } from './account-cancellation-detail.component';
import { ComplimentaryGrantComponent } from './complimentary-grant.component';
import { devicePermitReaders } from './device-permit-api.service';
import { DevicePermitPanelComponent } from './device-permit-panel.component';
import {
  accountUuidPattern,
  linkedAttentionFocusSelectors,
  parseAccountQueryLink,
  statusRetryFocusSelectors,
  type LinkedFocus,
  type LinkedKind,
} from './linked-attention-link';
import { TrialExtensionComponent } from './trial-extension.component';
import { AccessAttentionApi, type AccessAttentionItem } from '../attention/access-attention-api.service';
import { restoreTriggerFocus } from '../attention/attention-focus';
import { NotificationPreviewComponent } from '../notifications/notification-preview.component';
import { formatUtcExact } from '../notifications/notification-preview-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session';
type LinkedState = 'none' | 'loading' | 'open' | 'resolved' | 'invalid' | 'denied' | 'session' | 'unavailable';

/**
 * Read-only account access status for Support and commercial operators. The server decides redaction and
 * re-checks the live grant; this page only clears its view when grants change and drops late answers.
 */
@Component({
  selector: 'adm-account-status-page',
  imports: [AdminRecordPickerComponent,
    TranslocoPipe,
    ZonedInstantComponent,
    IbButtonDirective,
    IbKbdComponent,
    LucideArrowLeft,
    LucideArrowRight,
    RouterLink,
    ComplimentaryGrantComponent,
    TrialExtensionComponent,
    AccountCancellationDetailComponent,
    DevicePermitPanelComponent,
    NotificationPreviewComponent,
  ],
  templateUrl: './account-status-page.component.html',
  styleUrls: ['../form-page.css', './account-status-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class AccountStatusPageComponent {
  private readonly finance = injectFinanceUpdates();
  private readonly api = inject(AccountStatusApi);
  private readonly attentionApi = inject(AccessAttentionApi, { optional: true });
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly session = inject(SESSION_PORT);
  private readonly tasks = inject(PendingTasks);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly transloco = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly accountInputEl = viewChild<AdminRecordPickerComponent>('accountInputEl');

  protected readonly language = injectAdminLanguage();
  protected readonly mayRead = computed(
    () =>
      this.session.state() === 'authenticated' &&
      this.session.capabilities().some((grant) => (statusReaders as readonly string[]).includes(grant)),
  );
  protected readonly mayReadDevicePermits = computed(
    () =>
      this.session.state() === 'authenticated' &&
      this.session.capabilities().some((grant) => (devicePermitReaders as readonly string[]).includes(grant)),
  );
  protected readonly mayLookup = computed(() => this.mayRead() || this.mayReadDevicePermits());
  /** Only a Licensing Manager is offered the grant editor; the server re-checks the live grant and recent MFA. */
  protected readonly mayGrant = computed(
    () => this.mayRead() && this.session.capabilities().includes('licensing-manager'),
  );
  protected readonly accountId = signal('');
  protected readonly selected = signal<string | null>(null);
  protected readonly status = signal<AccountStatus | null>(null);
  protected readonly trialShops = computed(
    () => this.status()?.items.filter((item) => item.status.basis === 'Trial').flatMap((item) => item.coveredShops) ?? [],
  );
  /** Shops named by the loaded status, offered as the device panel's filter. */
  protected readonly accountShops = computed(() => [
    ...new Map(
      (this.status()?.items ?? []).flatMap((item) => item.coveredShops).map((shop) => [shop.shopId, shop] as const),
    ).values(),
  ]);
  protected readonly closures = signal<readonly ProviderClosure[] | null>(null);
  protected readonly closureUnavailable = signal(false);
  protected readonly closureStates = {
    Superseded: 'Superseded without merchant acknowledgement',
    Pending: 'Pending merchant acknowledgement',
    Applied: 'Acknowledged by merchant service',
    NeedsReview: 'Needs review',
  };
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly states = stateLabels;
  protected readonly bases = basisLabels;
  protected readonly syncStates = { Pending: 'Saved, waiting for confirmation', Applied: 'Applied', NeedsReview: 'Needs review' };
  protected readonly deliveries = {
    Queued: 'Queued',
    Retrying: 'Retrying',
    AwaitingAcknowledgement: 'Awaiting acknowledgement',
    Acknowledged: 'Acknowledged',
    DeadLetter: 'Delivery attempts exhausted',
  };
  protected readonly hasSynchronization = computed(() =>
    this.status()?.items.some((item) => item.coveredShops.some((shop) => shop.synchronization)),
  );
  protected readonly accountEnforced = computed<boolean | null>(() => {
    const current = this.status();
    if (!current) return null;
    return current.observeOnly === false
      || current.items.some((item) => item.coveredShops.some((shop) => !!shop.synchronization?.enforcementActivatedAt));
  });
  protected readonly focusedSection = signal<LinkedFocus | null>(null);
  protected readonly focusedTerm = signal<string | null>(null);
  protected readonly linkedState = signal<LinkedState>('none');
  protected readonly linkedItem = signal<AccessAttentionItem | null>(null);

  private readonly queryParams = this.route ? toSignal(this.route.queryParamMap) : signal(null);
  private request?: Subscription;
  private closureRequest?: Subscription;
  private selectedAccount?: string;
  private linkedTarget: { readonly kind: LinkedKind; readonly itemId: string; readonly accountId: string } | null = null;
  private generation = 0;
  private linkGeneration = 0;

  constructor() {
    effect(() => {
      this.session.capabilities();
      this.session.state();
      const params = this.queryParams();
      untracked(() => {
        this.selectedAccount = undefined;
        this.selected.set(null);
        this.reset();
        this.clearLink();
        if (params) {
          this.applyQueryLink(params);
        }
      });
    });
    effect(() => {
      const { version, denied } = this.finance();
      if (!version) return;
      untracked(() => {
        const account = this.selectedAccount;
        if (denied) this.reset();
        // Support-only readers use the account-status API and never subscribe to finance activity.
        if (account && this.mayRead()) this.read(account, undefined, !denied);
      });
    });
    this.shortcuts.registerMany(
      [
        {
          id: 'accounts-focus-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('resolution.common.accountId'),
          group: this.transloco.translate('resolution.account.title'),
          run: () => this.accountInputEl()?.focus(),
        },
      ],
      this.destroyRef,
    );
    this.destroyRef.onDestroy(() => {
      this.request?.unsubscribe();
      this.closureRequest?.unsubscribe();
      this.linkGeneration++;
    });
  }

  protected changeAccount(id: string): void {
    if (id === this.accountId()) return;
    this.reset();
    this.clearLink();
    this.selectedAccount = undefined;
    this.selected.set(null);
    this.accountId.set(id);
  }

  protected lookup(event: Event): void {
    event.preventDefault();
    const account = this.accountId().trim().toLowerCase();
    if (!accountUuidPattern.test(account) || !this.mayLookup()) return;
    this.clearLink();
    this.selectedAccount = account;
    this.selected.set(account);
    if (this.mayRead()) this.read(account);
  }

  /** Refresh the evaluated account terms after an access change. */
  protected reload(trigger?: HTMLElement): void {
    const account = this.selectedAccount;
    if (account && this.mayRead()) this.read(account, trigger);
  }

  protected retryLinked(trigger?: HTMLElement): void {
    if (!this.linkedTarget || !this.mayRead() || !this.attentionApi) return;
    void this.revalidateLinkedItem(this.linkedTarget.kind, this.linkedTarget.itemId, this.linkedTarget.accountId, trigger);
  }

  protected revalidate(): void {
    const account = this.selectedAccount;
    if (!account || account !== this.accountId().trim().toLowerCase() || !this.mayRead()) return;
    if (document.visibilityState !== 'visible' || (this.request && !this.request.closed)) return;
    this.read(account);
  }

  private applyQueryLink(params: { get(name: string): string | null }): void {
    const parsed = parseAccountQueryLink(params);
    if (parsed.state === 'empty') return;
    if (parsed.state === 'invalid') {
      this.linkedState.set('invalid');
      return;
    }

    this.accountId.set(parsed.account);
    this.focusedSection.set(parsed.focus);
    this.focusedTerm.set(parsed.term);
    if (!this.mayLookup()) {
      this.linkedState.set(this.session.state() === 'authenticated' ? 'denied' : 'session');
      return;
    }

    this.selectedAccount = parsed.account;
    this.selected.set(parsed.account);
    if (!this.mayRead()) {
      if (parsed.kind && parsed.item) this.linkedState.set('denied');
      return;
    }

    this.read(parsed.account);
    if (parsed.kind && parsed.item && this.attentionApi) {
      this.linkedTarget = { kind: parsed.kind, itemId: parsed.item, accountId: parsed.account };
      void this.revalidateLinkedItem(parsed.kind, parsed.item, parsed.account);
    }
  }

  private async revalidateLinkedItem(kind: LinkedKind, itemId: string, accountId: string, trigger?: HTMLElement): Promise<void> {
    const generation = ++this.linkGeneration;
    this.linkedState.set('loading');
    const done = this.tasks.add();
    try {
      const result = await firstValueFrom(defer(() => this.attentionApi!.readItem(kind, itemId, accountId)).pipe(
        retry({
          count: 1,
          delay: (error: unknown) => error instanceof HttpErrorResponse && error.status === 503
            ? timer(150).pipe(filter(() => generation === this.linkGeneration))
            : throwError(() => error),
        }),
        takeUntilDestroyed(this.destroyRef),
      ));
      if (generation !== this.linkGeneration) return;
      const found = result.items.find((entry) => entry.itemId.toLowerCase() === itemId) ?? null;
      this.linkedItem.set(found);
      this.linkedState.set(found ? 'open' : 'resolved');
      restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, linkedAttentionFocusSelectors);
    } catch (error: unknown) {
      if (generation !== this.linkGeneration) return;
      const code = error instanceof HttpErrorResponse ? error.status : 0;
      this.linkedState.set(code === 401 ? 'session' : code === 403 ? 'denied' : 'unavailable');
      restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, linkedAttentionFocusSelectors);
    } finally {
      done();
    }
  }

  private read(account: string, trigger?: HTMLElement, background = false): void {
    if (background) {
      this.request?.unsubscribe();
      this.closureRequest?.unsubscribe();
      this.generation++;
    } else this.reset();
    const generation = this.generation;
    if (!background) this.outcome.set('loading');
    this.closureRequest = this.api.closures(account).subscribe({
      next: (rows) => {
        if (generation === this.generation) this.closures.set(rows);
      },
      error: () => {
        if (generation === this.generation) {
          this.closures.set(null);
          this.closureUnavailable.set(true);
        }
      },
    });
    this.request = this.api.read(account).subscribe({
      next: (status) => {
        if (generation !== this.generation) return;
        this.status.set(status);
        this.outcome.set('idle');
        restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, statusRetryFocusSelectors);
      },
      error: (error: unknown) => {
        if (generation !== this.generation) return;
        this.status.set(null);
        const code = error instanceof HttpErrorResponse ? error.status : 0;
        this.outcome.set(code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing' : 'unavailable');
        restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, statusRetryFocusSelectors);
      },
    });
  }

  /** Deadlines and recorded timestamps are shown to the exact recorded second and fraction in the active language. */
  protected exact(value: string | null): string | null {
    return formatIstExact(value, this.language());
  }

  protected utc(value: string | null): string | null {
    return formatUtcExact(value, this.language());
  }

  protected rupees(paise: number | null): string {
    this.language();
    return paise === null
      ? this.transloco.translate('resolution.account.notRecorded')
      : new Intl.NumberFormat(this.language(), { style: 'currency', currency: 'INR' }).format(paise / 100);
  }

  protected stateLabel(state: string): string {
    return this.translateLabel(`resolution.account.states.${state}`, this.states[state] ?? state);
  }

  protected basisLabel(basis: string): string {
    return this.translateLabel(`resolution.account.bases.${basis}`, this.bases[basis] ?? basis);
  }

  private translateLabel(key: string, fallback: string): string {
    this.language();
    const value = this.transloco.translate(key);
    return value === key ? fallback : value;
  }

  private clearLink(): void {
    this.linkGeneration++;
    this.linkedTarget = null;
    this.focusedSection.set(null);
    this.focusedTerm.set(null);
    this.linkedItem.set(null);
    this.linkedState.set('none');
  }

  private reset(): void {
    this.request?.unsubscribe();
    this.closureRequest?.unsubscribe();
    this.generation++;
    this.closures.set(null);
    this.closureUnavailable.set(false);
    this.status.set(null);
    this.outcome.set('idle');
  }
}
