import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoService, TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective, IbPageHeaderComponent, IbTagComponent } from '@intelibill/ui';
import { LucideArrowLeft, LucideArrowRight, LucideRefreshCw } from '@lucide/angular';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { isUuid } from '../checkout/checkout.models';
import { formatBillingInstant } from '../status/subscription-status.models';
import {
  CoverageTransferDrafts,
  CoverageTransferService,
  type CoveredShop,
  type TransferDecision,
  type TransferIntent,
  type TransferItem,
  type TransferPreview,
  type TransferPurpose,
  type TransferScope,
  type TransferShopView,
  type TransferTreatment,
} from './coverage-transfer.service';

const COVERED_SHOP_PAGE_SIZE = 50;
const ACKS = ['ackShop', 'ackTreatment', 'ackPermits', 'ackUnknown', 'ackBills'] as const;

/**
 * CoverageTransferConsent: request a coverage transfer of one named shop to another billing account and collect the three owner
 * consents. Nothing on this page changes coverage, access or bills; a fully consented request awaits provider review.
 */
@Component({
  selector: 'app-coverage-transfer-page',
  standalone: true,
  imports: [
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideArrowRight,
    LucideRefreshCw,
  ],
  templateUrl: './coverage-transfer-page.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class CoverageTransferPageComponent {
  private readonly api = inject(CoverageTransferService);
  private readonly storage = inject(CoverageTransferDrafts);
  private readonly context = inject(ShopContextService);
  private readonly locale = inject(LocalizationService);
  private readonly transloco = inject(TranslocoService);
  private readonly route = inject(ActivatedRoute);
  private readonly params = toSignal(this.route.paramMap, { initialValue: this.route.snapshot.paramMap });

  private readonly query = toSignal(this.route.queryParamMap);

  protected readonly acks = ACKS;
  protected readonly scope = computed<TransferScope | null>(() => {
    const owner = this.context.scope(), params = this.params(), account = params.get('accountId');
    return owner && account ? {
      ...owner, account,
      term: params.get('termId') ?? '',
      target: params.get('shopId') ?? '',
      transferId: params.get('transferId') ?? '',
    } : null;
  });

  protected readonly shops = signal<readonly CoveredShop[]>([]);
  protected readonly moreShops = signal(false);
  private shopPage = 1;
  protected readonly items = signal<TransferItem[] | null>(null);
  protected readonly owner = signal<TransferShopView | null>(null);
  protected readonly review = signal<TransferPreview | null>(null);
  protected readonly shopId = signal('');
  protected readonly destination = computed(() => {
    const id = this.query()?.get('sharedAccount')?.toLowerCase();
    return isUuid(id) && id !== this.scope()?.account ? id : '';
  });
  protected readonly treatment = signal<TransferTreatment>('RetainUntilPaidThrough');
  protected readonly cutover = signal('');
  protected readonly reason = signal('');
  protected readonly confirms = signal(ACKS.map(() => false));
  protected readonly draft = signal<TransferIntent | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  protected readonly selectedShopLabel = computed(() => {
    const row = this.shops().find(shop => shop.shopId === this.shopId());
    return row ? this.shopLabel(row) : null;
  });
  protected readonly canReview = computed(() => this.selectedShopLabel() !== null && isUuid(this.destination())
    && (this.treatment() === 'RetainUntilPaidThrough' || !!this.cutover().trim()));
  protected readonly ready = computed(() => !!this.review() && !!this.reason().trim() && this.confirms().every(Boolean));

  constructor() {
    effect(() => {
      const s = this.scope();
      this.destination();
      untracked(() => {
        this.clearProtected();
        this.resetForm();
        if (s) void this.load(s);
      });
    });
  }

  protected async load(s: TransferScope) {
    this.busy.set(true);
    this.error.set('');
    try {
      if (s.transferId) {
        const row = await this.api.owner(s);
        if (this.matchesCurrentTransfer(s, row)) {
          this.draft.set(this.storage.read(s));
          this.owner.set(row);
        }
        return;
      }
      const [items, choices] = await Promise.all([this.api.list(s), s.term ? this.api.coveredShops(s) : null]);
      if (s !== this.scope()) return;
      this.draft.set(this.storage.read(s));
      this.items.set(items);
      this.shops.set(choices?.coveredShops ?? []);
      this.shopPage = 1;
      this.moreShops.set(choices?.hasMore === true && choices.coveredShops.length === COVERED_SHOP_PAGE_SIZE);
      if (this.shopId() && !this.shops().some(row => row.shopId === this.shopId())) this.edit(() => this.shopId.set(''));
    } catch {
      if (s === this.scope()) {
        this.clearProtected();
        this.error.set('billing.unavailable');
      }
    } finally { if (s === this.scope()) this.busy.set(false); }
  }

  private matchesCurrentTransfer(s: TransferScope, row: TransferShopView) {
    return s === this.scope() && row.shopId === s.target && row.transferId === s.transferId;
  }

  protected revalidate(): void {
    const scope = this.scope();
    if (scope && !this.busy() && !document.hidden) void this.load(scope);
  }

  private clearProtected(): void {
    this.items.set(null);
    this.owner.set(null);
    this.shops.set([]);
    this.moreShops.set(false);
    this.draft.set(null);
    this.edit(() => this.shopId.set(''));
  }

  protected async moreCoveredShops(): Promise<void> {
    const scope = this.scope();
    if (!scope?.term || this.busy() || !this.moreShops()) return;
    const page = this.shopPage + 1;
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await this.api.coveredShops(scope, page);
      if (scope !== this.scope()) return;
      this.shopPage = page;
      this.moreShops.set(result.hasMore === true && result.coveredShops.length === COVERED_SHOP_PAGE_SIZE);
      this.shops.update(rows => [...new Map([...rows, ...result.coveredShops].map(row => [row.shopId, row])).values()]);
    } catch {
      if (scope === this.scope()) this.error.set('billing.unavailable');
    } finally {
      if (scope === this.scope()) this.busy.set(false);
    }
  }

  protected shopLabel(shop: CoveredShop): string {
    return [shop.shopName, shop.city, shop.shopReference].filter(Boolean).join(' · ');
  }

  /** Step one: show the named impact, dates, permits and unknown queues before anything can be requested. */
  protected async preview() {
    const s = this.scope();
    if (!s || this.busy() || !this.canReview()) return;
    this.busy.set(true);
    this.error.set('');
    this.review.set(null);
    try {
      const reviewed = this.treatment() === 'ReviewedAllocation';
      const row = await this.api.preview(s, {
        destinationAccountId: this.destination().trim(), shopId: this.shopId(),
        treatment: this.treatment(), cutoverAt: reviewed ? this.cutover().trim() : null,
      });
      if (s === this.scope() && row.shopId === this.shopId() && row.destinationAccountId === this.destination()) {
        this.review.set(row);
      }
    } catch { if (s === this.scope()) this.error.set('billing.coverageTransfer.previewFailed'); }
    finally { if (s === this.scope()) this.busy.set(false); }
  }

  /** Any change to the request inputs discards the reviewed impact and every acknowledgement. */
  protected edit(change: () => void) {
    change();
    this.review.set(null);
    this.confirms.set(ACKS.map(() => false));
  }

  protected setShop(value: string) { return () => this.shopId.set(value); }
  protected setCutover(value: string) { return () => this.cutover.set(value); }
  protected setTreatment(value: string) {
    return () => this.treatment.set(value === 'ReviewedAllocation' ? 'ReviewedAllocation' : 'RetainUntilPaidThrough');
  }

  protected onReasonInput(event: Event): void {
    this.reason.set((event.target as HTMLTextAreaElement).value);
  }

  protected tick(index: number, checked: boolean) {
    this.confirms.update(flags => flags.map((v, i) => i === index ? checked : v));
  }

  protected instant(at: string | null) {
    return at ? formatBillingInstant(at, this.locale.currentLanguage(), true) : '';
  }

  protected accepted(item: TransferItem) {
    return item.consents.filter(c => c.status === 'Accepted').length;
  }

  protected status(item: TransferItem, purpose: TransferPurpose) {
    return item.consents.find(c => c.purpose === purpose)?.status ?? 'AwaitingConsent';
  }

  protected canDecide(state: string) {
    return state === 'AwaitingConsents' || state === 'ConsentsCollected' || state === 'Preparing' || state === 'Scheduled';
  }

  protected request() {
    const p = this.review();
    if (!p || !this.ready()) return;
    void this.dispatch({
      action: 'request',
      label:
        (this.selectedShopLabel() ?? p.shopName) +
        ' → ' +
        this.transloco.translate('billing.labels.destinationConsent'),
      body: {
        operationKey: crypto.randomUUID(),
        destinationAccountId: p.destinationAccountId,
        shopId: p.shopId,
        treatment: p.treatment,
        cutoverAt: p.cutoverAt,
        reason: this.reason().trim(),
        expectedSourceAffiliationId: p.sourceAffiliationId,
        expectedSourcePaidThroughAt: p.sourcePaidThroughAt,
        expectedSourceOwnerRevision: p.sourceOwnerRevision,
        expectedEvidenceDigest: p.evidenceDigest,
        acknowledgedNamedShop: true,
        acknowledgedRemainingAccessTreatment: true,
        acknowledgedExistingPermits: true,
        acknowledgedUnknownDisconnectedQueues: true,
        acknowledgedHistoricalBillsStay: true,
      },
    });
  }

  /** One explicit decision for exactly one purpose, bound to the revision, terms and authority revision on screen. */
  protected decide(action: TransferDecision, purpose: TransferPurpose, shown: TransferItem | TransferShopView) {
    const authority = 'authorityRevision' in shown ? shown.authorityRevision : shown.viewerAuthorityRevision;
    if (authority === null) return;
    void this.dispatch({
      action, purpose, transferId: shown.transferId, label: `${shown.shopName}: ${purpose}`,
      body: {
        operationKey: crypto.randomUUID(), expectedProposalRevision: shown.proposalRevision,
        expectedTermsDigest: shown.termsDigest, expectedAuthorityRevision: authority,
      },
    });
  }

  protected async dispatch(command: TransferIntent, retry = false) {
    const s = this.scope();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const saved = retry ? this.storage.read(s) : await this.storage.freeze(s, command);
      if (s !== this.scope()) return;
      this.draft.set(saved);
      if (!saved || saved.body.operationKey !== command.body.operationKey) {
        this.error.set('billing.slot.pendingConflict');
        return;
      }
      await this.api.send(s, saved);
      await this.storage.settle(s, saved.body.operationKey);
      if (s === this.scope()) {
        this.resetForm();
        await this.load(s);
      }
    } catch (e) {
      if (s !== this.scope()) return;
      // Only a definite refusal releases the frozen intent; a timeout, 404 or outage keeps it for an exact retry.
      if (this.isRejectedRequest(e)) {
        await this.storage.settle(s, command.body.operationKey);
        if (s === this.scope()) await this.load(s);
      }
      if (s === this.scope()) this.error.set('billing.unavailable');
    } finally { if (s === this.scope()) this.busy.set(false); }
  }

  private isRejectedRequest(e: unknown) {
    return e instanceof HttpErrorResponse && [400, 409].includes(e.status) && e.error?.code !== 'Billing.OperationPayloadMismatch';
  }

  private resetForm() {
    this.review.set(null);
    this.shopId.set('');
    this.cutover.set('');
    this.treatment.set('RetainUntilPaidThrough');
    this.reason.set('');
    this.confirms.set(ACKS.map(() => false));
  }
}
