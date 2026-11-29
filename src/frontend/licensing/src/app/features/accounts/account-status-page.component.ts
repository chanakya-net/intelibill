import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  PendingTasks,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@ngneat/transloco';
import { ButtonDirective } from 'primeng/button';
import { firstValueFrom, type Subscription } from 'rxjs';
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
import { isLinkedFocus, type LinkedFocus, type LinkedKind, linkedKind } from './linked-attention-link';
import { TrialExtensionComponent } from './trial-extension.component';
import { AccessAttentionApi, type AccessAttentionItem } from '../attention/access-attention-api.service';
import { NotificationPreviewComponent } from '../notifications/notification-preview.component';
import { formatUtcExact } from '../notifications/notification-preview-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session';
type LinkedState = 'none' | 'loading' | 'open' | 'resolved' | 'invalid' | 'denied' | 'session' | 'unavailable';

const accountPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * Read-only account access status for Support and commercial operators. The server decides redaction and
 * re-checks the live grant; this page only clears its view when grants change and drops late answers.
 */
@Component({
  selector: 'adm-account-status-page',
  imports: [
    TranslocoPipe,
    ZonedInstantComponent,
    ButtonDirective,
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
  private readonly api = inject(AccountStatusApi);
  private readonly attentionApi = inject(AccessAttentionApi, { optional: true });
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly session = inject(SESSION_PORT);
  private readonly tasks = inject(PendingTasks);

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
    Superseded: 'Superseded without merchant acknowledgement', Pending: 'Pending merchant acknowledgement',
    Applied: 'Acknowledged by merchant service', NeedsReview: 'Needs review',
  };
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly states = stateLabels;
  protected readonly bases = basisLabels;
  protected readonly syncStates = { Pending: 'Saved, waiting for confirmation', Applied: 'Applied', NeedsReview: 'Needs review' };
  protected readonly deliveries = {
    Queued: 'Queued', Retrying: 'Retrying', AwaitingAcknowledgement: 'Awaiting acknowledgement',
    Acknowledged: 'Acknowledged', DeadLetter: 'Delivery attempts exhausted',
  };
  protected readonly hasSynchronization = computed(() =>
    this.status()?.items.some((item) => item.coveredShops.some((shop) => shop.synchronization)),
  );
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
    inject(DestroyRef).onDestroy(() => {
      this.request?.unsubscribe();
      this.closureRequest?.unsubscribe();
      this.linkGeneration++;
    });
  }

  protected lookup(event: Event) {
    event.preventDefault();
    const account = this.accountId().trim().toLowerCase();
    if (!accountPattern.test(account) || !this.mayLookup()) return;
    this.clearLink();
    this.selectedAccount = account;
    this.selected.set(account);
    if (this.mayRead()) this.read(account);
  }

  /** Refresh the evaluated account terms after an access change. */
  protected reload() {
    const account = this.selectedAccount;
    if (account && this.mayRead()) this.read(account);
  }

  protected retryLinked() {
    if (!this.linkedTarget || !this.mayRead() || !this.attentionApi) return;
    void this.revalidateLinkedItem(this.linkedTarget.kind, this.linkedTarget.itemId, this.linkedTarget.accountId);
  }

  protected revalidate() {
    const account = this.selectedAccount;
    if (!account || account !== this.accountId().trim().toLowerCase() || !this.mayRead()) return;
    if (document.visibilityState !== 'visible' || (this.request && !this.request.closed)) return;
    this.read(account);
  }

  private applyQueryLink(params: { get(name: string): string | null }) {
    const rawAccount = params.get('account')?.trim().toLowerCase() ?? null;
    const rawFocus = params.get('focus')?.trim() ?? null;
    const rawTerm = params.get('term')?.trim().toLowerCase() ?? null;
    const rawShop = params.get('shop')?.trim().toLowerCase() ?? null;
    const rawItem = params.get('item')?.trim().toLowerCase() ?? null;
    const rawKind = params.get('kind')?.trim() ?? null;
    if (!rawAccount && !rawFocus && !rawTerm && !rawShop && !rawItem && !rawKind) return;

    const focus = rawFocus !== null && isLinkedFocus(rawFocus) ? rawFocus : null;
    const kind = rawFocus !== null && focus === null ? 'invalid' : linkedKind(focus, rawKind);
    const badAccount = !rawAccount || !accountPattern.test(rawAccount);
    const badTerm = rawTerm !== null && !accountPattern.test(rawTerm);
    const badShop = rawShop !== null && !accountPattern.test(rawShop);
    const badItem = rawItem !== null && !accountPattern.test(rawItem);
    if (badAccount || kind === 'invalid' || badTerm || badShop || badItem) {
      this.linkedState.set('invalid');
      return;
    }

    this.accountId.set(rawAccount);
    this.focusedSection.set(focus);
    this.focusedTerm.set(rawTerm);
    if (!this.mayLookup()) {
      this.linkedState.set(this.session.state() === 'authenticated' ? 'denied' : 'session');
      return;
    }

    this.selectedAccount = rawAccount;
    this.selected.set(rawAccount);
    if (!this.mayRead()) {
      if (kind && rawItem) this.linkedState.set('denied');
      return;
    }

    this.read(rawAccount);
    if (kind && rawItem && this.attentionApi) {
      this.linkedTarget = { kind, itemId: rawItem, accountId: rawAccount };
      void this.revalidateLinkedItem(kind, rawItem, rawAccount);
    }
  }

  private async revalidateLinkedItem(kind: LinkedKind, itemId: string, accountId: string) {
    const generation = ++this.linkGeneration;
    this.linkedState.set('loading');
    const done = this.tasks.add();
    try {
      const result = await firstValueFrom(this.attentionApi!.readItem(kind, itemId, accountId));
      if (generation !== this.linkGeneration) return;
      const found = result.items.find((entry) => entry.itemId.toLowerCase() === itemId) ?? null;
      this.linkedItem.set(found);
      this.linkedState.set(found ? 'open' : 'resolved');
    } catch (error: unknown) {
      if (generation !== this.linkGeneration) return;
      const code = error instanceof HttpErrorResponse ? error.status : 0;
      this.linkedState.set(code === 401 ? 'session' : code === 403 ? 'denied' : 'unavailable');
    } finally {
      done();
    }
  }

  private read(account: string) {
    this.reset();
    const generation = this.generation;
    this.outcome.set('loading');
    this.closureRequest = this.api.closures(account).subscribe({
      next: (rows) => {
        if (generation === this.generation) this.closures.set(rows);
      },
      error: () => {
        if (generation === this.generation) this.closureUnavailable.set(true);
      },
    });
    this.request = this.api.read(account).subscribe({
      next: (status) => {
        if (generation !== this.generation) return;
        this.status.set(status);
        this.outcome.set('idle');
      },
      error: (error: unknown) => {
        if (generation !== this.generation) return;
        const code = error instanceof HttpErrorResponse ? error.status : 0;
        this.outcome.set(code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing' : 'unavailable');
      },
    });
  }

  /** Deadlines and recorded timestamps are shown to the exact recorded second and fraction in the active language. */
  protected exact(value: string | null) {
    return formatIstExact(value, this.language());
  }

  protected utc(value: string | null) {
    return formatUtcExact(value, this.language());
  }

  protected rupees(paise: number | null) {
    return paise === null
      ? 'Not recorded'
      : new Intl.NumberFormat(this.language(), { style: 'currency', currency: 'INR' }).format(paise / 100);
  }

  private clearLink() {
    this.linkGeneration++;
    this.linkedTarget = null;
    this.focusedSection.set(null);
    this.focusedTerm.set(null);
    this.linkedItem.set(null);
    this.linkedState.set('none');
  }

  private reset() {
    this.request?.unsubscribe();
    this.closureRequest?.unsubscribe();
    this.generation++;
    this.closures.set(null);
    this.closureUnavailable.set(false);
    this.status.set(null);
    this.outcome.set('idle');
  }
}
