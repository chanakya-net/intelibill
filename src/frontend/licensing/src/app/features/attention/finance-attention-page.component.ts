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
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonDirective } from 'primeng/button';
import { firstValueFrom } from 'rxjs';
import { ADMIN_NOTIFICATION_LANGUAGES, injectAdminLanguage } from '../../core/i18n/admin-languages';
import { AdminSessionService } from '../auth/admin-session.service';
import { formatPaiseText, formatUtcIn } from '../reports/billing-money-report-api.service';
import { restoreAttentionFocus } from './attention-focus';
import { describeInvoiceTarget } from './invoice-target-duration';
import {
  FinanceAttentionApi,
  type FinanceAttentionAction,
  type FinanceAttentionFilter,
  type FinanceAttentionItem,
  type FinanceAttentionKind,
  type FinanceAttentionResponse,
  financeAttentionKinds,
  resolutionLink,
} from './finance-attention-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'session' | 'invalid' | 'unavailable' | 'restart';
type KindOption = 'All' | FinanceAttentionKind;

const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/**
 * Billing-only finance attention queue. Surfaces current unresolved captures, unmatched money, unknown/failed refunds
 * and missing accounting invoices, linking directly to each existing authorized workflow without duplicating any
 * financial mutation. Generation and authority guards discard stale or unauthorized responses immediately.
 */
@Component({
  selector: 'adm-finance-attention-page',
  imports: [ButtonDirective, RouterLink, TranslocoDirective, TranslocoPipe],
  templateUrl: './finance-attention-page.component.html',
  styleUrls: ['../form-page.css', './finance-attention-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinanceAttentionPageComponent {
  private readonly api = inject(FinanceAttentionApi);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly tasks = inject(PendingTasks);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly kindOptions: readonly KindOption[] = ['All', ...financeAttentionKinds];
  protected readonly language = injectAdminLanguage();
  protected readonly accountInput = signal('');
  protected readonly selectedKind = signal<KindOption>('All');
  protected readonly activeFilter = signal<FinanceAttentionFilter | null>(null);
  protected readonly response = signal<FinanceAttentionResponse | null>(null);
  protected readonly items = signal<readonly FinanceAttentionItem[]>([]);
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly loadingMore = signal(false);

  protected readonly mayRead = computed(
    () => this.session.state() === 'authenticated' && this.session.capabilities().includes('billing'),
  );
  private readonly authority = computed(() =>
    [
      this.session.adminId(),
      this.session.sessionId(),
      this.session.state(),
      this.session.capabilities().join(','),
      this.mayRead(),
    ].join('|'),
  );

  private generation = 0;

  constructor() {
    effect(() => {
      this.authority();
      untracked(() => this.load(this.activeFilter() ?? this.draftFilter()));
    });
    inject(DestroyRef).onDestroy(() => this.generation++);
  }

  protected onLanguageChange(event: Event) {
    const code = (event.target as HTMLSelectElement).value;
    this.transloco.setActiveLang(code);
  }

  protected onAccountInput(event: Event) {
    this.accountInput.set((event.target as HTMLInputElement).value);
  }

  protected selectKind(option: KindOption) {
    if (this.selectedKind() === option) {
      return;
    }

    this.selectedKind.set(option);
    this.load(this.draftFilter());
  }

  protected apply(event: Event) {
    event.preventDefault();
    this.load(this.draftFilter());
  }

  protected refresh() {
    this.load(this.activeFilter() ?? this.draftFilter());
  }

  protected retry(trigger?: HTMLElement) {
    this.load(this.activeFilter() ?? this.draftFilter(), trigger);
  }

  protected more(trigger?: HTMLElement) {
    const filter = this.activeFilter();
    const after = this.response()?.nextCursor ?? null;
    const generation = this.generation;
    if (!filter || !after || this.loadingMore()) {
      return;
    }

    this.loadingMore.set(true);
    void this.read(generation, filter, after, trigger);
  }

  protected link(action: FinanceAttentionAction) {
    return resolutionLink(action);
  }

  protected readonly invoiceTarget = computed(() => {
    const policy = this.response()?.invoiceIssuancePolicy;
    if (!policy || policy.status === 'NotConfigured') return null;
    return policy.status === 'Configured' ? describeInvoiceTarget(policy.targetDuration, this.language()) : { kind: 'invalid' as const };
  });

  protected paise(value: string) {
    return formatPaiseText(value, this.language());
  }

  protected utc(value: string | null) {
    return formatUtcIn(value, this.language());
  }

  protected statusKey(status: string) {
    return `financeAttention.status.${status}`;
  }

  protected actionKey(kind: FinanceAttentionAction['kind']) {
    return `financeAttention.action.${kind}`;
  }

  private draftFilter(): FinanceAttentionFilter | null {
    const rawAccount = this.accountInput().trim().toLowerCase();
    if (rawAccount !== '' && !uuid.test(rawAccount)) {
      return null;
    }

    const kind = this.selectedKind();
    return {
      accountId: rawAccount === '' ? null : rawAccount,
      kind: kind === 'All' ? null : kind,
    };
  }

  private load(filter: FinanceAttentionFilter | null, trigger?: HTMLElement) {
    const generation = ++this.generation;
    this.clear();
    this.activeFilter.set(filter);
    if (this.session.state() !== 'authenticated') {
      this.outcome.set('session');
      return;
    }

    if (!this.mayRead()) {
      this.outcome.set('denied');
      return;
    }

    if (!filter) {
      this.outcome.set('invalid');
      return;
    }

    void this.read(generation, filter, null, trigger);
  }

  private async read(generation: number, filter: FinanceAttentionFilter, after: string | null, trigger?: HTMLElement) {
    if (!after) {
      this.outcome.set('loading');
    }

    const done = this.tasks.add();
    try {
      const page = await firstValueFrom(this.api.read(filter, after));
      if (generation !== this.generation || (this.response()?.nextCursor ?? null) !== after) {
        return;
      }

      const shown = after ? this.items().length : 0;
      this.response.set(page);
      this.items.set(after ? [...this.items(), ...page.items] : page.items);
      this.outcome.set('idle');
      if (after) this.manageFocus(trigger, { kind: 'row', index: shown });
      else if (trigger) this.manageFocus(trigger, { kind: 'results' });
    } catch (error: unknown) {
      if (generation === this.generation) {
        this.refuse(error instanceof HttpErrorResponse ? error.status : 0);
        if (after || trigger) this.manageFocus(trigger, { kind: 'retry' });
      }
    } finally {
      if (after && generation === this.generation) {
        this.loadingMore.set(false);
      }

      done();
    }
  }

  private manageFocus(
    trigger: HTMLElement | undefined,
    target: { readonly kind: 'row'; readonly index: number } | { readonly kind: 'retry' } | { readonly kind: 'results' },
  ) {
    restoreAttentionFocus(this.host.nativeElement, this.injector, trigger, {
      row: '[data-testid="attention-row"]',
      retry: '[data-testid="attention-retry"]',
      resultCount: '[data-testid="attention-result-count"]',
    }, target);
  }

  private refuse(status: number) {
    this.generation++;
    this.clear();
    if (status === 401) {
      this.outcome.set('session');
    } else if (status === 403) {
      this.outcome.set('denied');
    } else if (status === 400) {
      this.outcome.set('invalid');
    } else if (status === 409) {
      this.outcome.set('restart');
    } else {
      this.outcome.set('unavailable');
    }
  }

  private clear() {
    this.response.set(null);
    this.items.set([]);
    this.loadingMore.set(false);
  }
}
