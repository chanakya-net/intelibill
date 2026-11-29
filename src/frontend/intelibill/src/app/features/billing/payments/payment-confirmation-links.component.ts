import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy, Component, DestroyRef, Injector, afterNextRender, computed, effect, inject, input, signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { TranslocoPipe, TranslocoService } from '@ngneat/transloco';
import { ButtonDirective } from 'primeng/button';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import { PaymentConfirmationService } from './payment-confirmation.service';
import { CONFIRMATION_PAGE_SIZE, type PaymentConfirmation } from './payment-confirmation.models';

type Announcement =
  | { readonly kind: 'none' | 'loading' }
  | { readonly kind: 'shown'; readonly count: number }
  | { readonly kind: 'started'; readonly reference: string };

const KEY = 'billing.checkout.payment.confirmation.';
const ACCOUNT_ACCESS_DENIED = 'Billing.AccountAccessDenied';

function isAuthorizationLoss(error: unknown): error is HttpErrorResponse {
  return error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403);
}

async function readProblemCode(error: HttpErrorResponse): Promise<string | null> {
  const direct = problemCode(error.error);
  if (direct) return direct;
  try {
    if (error.error instanceof Blob) return problemCode(JSON.parse(await error.error.text()));
    if (typeof error.error === 'string') return problemCode(JSON.parse(error.error));
  } catch {
    return null;
  }
  return null;
}

/**
 * Verified payment confirmations of one accepted order. One status line says what the last action did (loaded,
 * empty, download started); failures are a separate alert. Answers from a retired account/order scope are dropped,
 * and focus returns to the control that started the action (or the first new receipt after More).
 */
@Component({
  selector: 'app-payment-confirmation-links',
  imports: [RouterLink, TranslocoPipe, ButtonDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `section { display: grid; gap: 0.5rem; overflow-wrap: anywhere; } p[role='status']:empty { display: none; }`,
  template: `
    @let t = 'billing.checkout.payment.confirmation.';
    <section [attr.aria-label]="t + 'view' | transloco">
      <button #listButton pButton type="button" data-testid="confirmation-list" [disabled]="busy()"
        [label]="t + 'view' | transloco" (click)="load(false, listButton)"></button>
      <p>{{ t + 'disclaimer' | transloco }}</p>
      <p role="status" data-testid="confirmation-status">{{ announcement() }}</p>
      @for (row of rows(); track row.confirmationId) {
        <button #downloadButton pButton type="button" data-testid="confirmation-download" [disabled]="busy()"
          [label]="t + 'download' | transloco"
          [attr.aria-label]="t + 'downloadReference' | transloco: { reference: row.confirmationId }"
          (click)="download(row, downloadButton)"></button>
        <a data-testid="confirmation-request-refund"
          [routerLink]="['/billing/accounts', account(), 'refunds']"
          [queryParams]="{ order: order(), confirmation: row.confirmationId }">
          {{ 'billing.refunds.requestFromConfirmation' | transloco }}
        </a>
        <small>{{ t + 'sources.' + row.source | transloco }} · <code>{{ row.confirmationId }}</code></small>
      }
      @if (hasMore()) {
        <button #moreButton pButton type="button" data-testid="confirmation-more" [disabled]="busy()"
          [label]="t + 'more' | transloco" (click)="load(true, moreButton)"></button>
      }
      @if (error(); as failure) {
        <p role="alert">{{ (failure === 'denied' ? 'billing.checkout.payment.errors.denied' : t + failure) | transloco }}</p>
      }
    </section>
  `,})
export class PaymentConfirmationLinksComponent {
  readonly account = input.required<string>();
  readonly order = input.required<string>();
  private readonly context = inject(ShopContextService);
  private readonly api = inject(PaymentConfirmationService);
  private readonly blobs = inject(BlobDownloadService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly transloco = inject(TranslocoService);
  private readonly injector = inject(Injector);
  private readonly scope = computed(() => {
    const scope = this.context.scope();
    return scope ? { ...scope, account: this.account(), order: this.order() } : null;
  });
  protected readonly rows = signal<readonly PaymentConfirmation[]>([]);
  protected readonly busy = signal(false);
  protected readonly hasMore = signal(false);
  protected readonly error = signal<'listError' | 'error' | 'denied' | null>(null);
  private readonly status = signal<Announcement>({ kind: 'none' });
  private readonly language = toSignal(this.transloco.langChanges$, { initialValue: this.transloco.getActiveLang() });
  protected readonly announcement = computed(() => {
    this.language();
    const status = this.status();
    switch (status.kind) {
      case 'loading': return this.transloco.translate(`${KEY}loading`);
      case 'shown': return status.count === 0 ? this.transloco.translate(`${KEY}empty`)
        : this.transloco.translate(`${KEY}${status.count === 1 ? 'shownOne' : 'shown'}`, { count: status.count });
      case 'started': return this.transloco.translate(`${KEY}downloadStarted`, { reference: status.reference });
      default: return '';
    }
  });
  private destroyed = false;
  constructor() {
    inject(DestroyRef).onDestroy(() => { this.destroyed = true; });
    effect(() => {
      this.scope();
      this.rows.set([]);
      this.hasMore.set(false);
      this.busy.set(false);
      this.error.set(null);
      this.status.set({ kind: 'none' });
    });
  }
  protected load(more = false, trigger?: HTMLElement) {
    void this.run('listError', trigger, async scope => {
      const prior = more ? this.rows() : [];
      this.status.set({ kind: 'loading' });
      const rows = await this.api.list(scope, scope.order, prior.at(-1)?.confirmationId);
      if (this.destroyed || this.scope() !== scope) return;
      const combined = [...prior, ...rows];
      if (new Set(combined.map(row => row.confirmationId)).size !== combined.length) throw new Error('Repeated confirmation page');
      this.rows.set(combined);
      this.hasMore.set(rows.length === CONFIRMATION_PAGE_SIZE);
      this.status.set({ kind: 'shown', count: combined.length });
      return more && rows.length ? prior.length : undefined;
    });
  }
  protected download(row: PaymentConfirmation, trigger?: HTMLElement) {
    void this.run('error', trigger, async scope => {
      const blob = await this.api.document(scope, scope.order, row.confirmationId);
      if (this.destroyed || this.scope() !== scope) return;
      this.blobs.download(blob, `payment-confirmation-${row.confirmationId}.txt`);
      this.status.set({ kind: 'started', reference: row.confirmationId });
      return undefined;
    });
  }
  private async run(failure: 'listError' | 'error', trigger: HTMLElement | undefined,
    work: (scope: NonNullable<ReturnType<typeof this.scope>>) => Promise<number | undefined>) {
    const scope = this.scope();
    if (!scope || this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    let next: number | undefined;
    try { next = await work(scope); }
    catch (caught) { await this.handleFailure(scope, failure, caught); }
    finally {
      if (!this.destroyed && this.scope() === scope) {
        this.busy.set(false);
        this.restoreFocus(trigger, next);
      }
    }
  }
  private async handleFailure(scope: NonNullable<ReturnType<typeof this.scope>>, failure: 'listError' | 'error', caught: unknown) {
    if (this.destroyed || this.scope() !== scope) return;
    this.status.set({ kind: 'none' });
    if (!isAuthorizationLoss(caught)) {
      this.error.set(failure);
      return;
    }
    this.rows.set([]);
    this.hasMore.set(false);
    this.error.set('denied');
    if (caught.status === 403 && await readProblemCode(caught) === ACCOUNT_ACCESS_DENIED && !this.destroyed && this.scope() === scope) {
      this.authority.deny(scope.userId, scope.account, new HttpErrorResponse({
        status: 403, error: { code: ACCOUNT_ACCESS_DENIED },
      }));
    }
  }
  /** A disabled or removed trigger drops focus; return to the next receipt, trigger, last receipt, or list control. */
  private restoreFocus(trigger: HTMLElement | undefined, row: number | undefined) {
    const section = trigger?.closest('section');
    afterNextRender(() => {
      const active = document.activeElement;
      const lost = active === document.body || active === null || active === trigger || !!trigger?.contains(active);
      if (!lost) return;
      const downloads = section?.querySelectorAll<HTMLElement>('[data-testid="confirmation-download"]');
      const fallback = downloads && downloads.length > 0
        ? downloads[downloads.length - 1]
        : section?.querySelector<HTMLElement>('[data-testid="confirmation-list"]') ?? undefined;
      const target = row !== undefined ? downloads?.[row] : (trigger?.isConnected ? trigger : fallback);
      if (target?.isConnected) (target.querySelector<HTMLElement>('button') ?? target).focus();
    }, { injector: this.injector });
  }
}
