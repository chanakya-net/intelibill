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
import { formatIstExact } from '../accounts/account-status-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import { formatUtcExact } from '../notifications/notification-preview-api.service';
import { restoreAttentionFocus } from './attention-focus';
import {
  AccessAttentionApi,
  type AccessAttentionAction,
  type AccessAttentionFilter,
  type AccessAttentionItem,
  type AccessAttentionKind,
  type AccessAttentionResponse,
  accessAttentionCount,
  accessResolutionLink,
  allowedAccessKinds,
  parseAccessWindow,
} from './access-attention-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'session' | 'invalid' | 'unavailable' | 'restart';
type KindOption = 'All' | AccessAttentionKind;

const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/**
 * Role-filtered access and delivery attention queue. Surfaces ending exceptions, pending capacity changes, stale
 * acknowledgements (with saved-vs-applied state and device permit observations), dead letters and open reviewed
 * recoveries, linking each row to its existing authorized workflow without posting mutations.
 */
@Component({
  selector: 'adm-access-attention-page',
  imports: [ButtonDirective, RouterLink, TranslocoDirective, TranslocoPipe],
  templateUrl: './access-attention-page.component.html',
  styleUrls: ['../form-page.css', './finance-attention-page.component.css', './access-attention-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class AccessAttentionPageComponent {
  private readonly api = inject(AccessAttentionApi);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly tasks = inject(PendingTasks);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly language = injectAdminLanguage();
  protected readonly accountInput = signal('');
  protected readonly selectedKind = signal<KindOption>('All');
  protected readonly endingWindowInput = signal('');
  protected readonly ackAgeInput = signal('');
  protected readonly activeFilter = signal<AccessAttentionFilter | null>(null);
  protected readonly response = signal<AccessAttentionResponse | null>(null);
  protected readonly items = signal<readonly AccessAttentionItem[]>([]);
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly loadingMore = signal(false);

  protected readonly allowedKinds = computed(() => allowedAccessKinds(this.session.capabilities()));
  protected readonly kindOptions = computed<readonly KindOption[]>(() => ['All', ...this.allowedKinds()]);
  protected readonly mayRead = computed(
    () => this.session.state() === 'authenticated' && this.allowedKinds().length > 0,
  );
  protected readonly showEndingWindow = computed(() => this.allowedKinds().includes('EndingException'));
  protected readonly showAckWindow = computed(() => this.allowedKinds().includes('StaleAcknowledgement'));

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
  private inFlight = false;

  constructor() {
    effect(() => {
      this.authority();
      untracked(() => {
        const current = this.selectedKind();
        if (current !== 'All' && !this.allowedKinds().includes(current)) {
          this.selectedKind.set('All');
        }

        this.load(this.draftFilter());
      });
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

  protected onEndingWindowChange(event: Event) {
    this.endingWindowInput.set((event.target as HTMLSelectElement).value);
    this.load(this.draftFilter());
  }

  protected onAckAgeChange(event: Event) {
    this.ackAgeInput.set((event.target as HTMLSelectElement).value);
    this.load(this.draftFilter());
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

  protected resetFilters() {
    this.accountInput.set('');
    this.selectedKind.set('All');
    this.endingWindowInput.set('');
    this.ackAgeInput.set('');
    this.load(this.draftFilter());
  }

  protected refresh() {
    this.load(this.activeFilter() ?? this.draftFilter());
  }

  protected retry(trigger?: HTMLElement) {
    this.load(this.activeFilter() ?? this.draftFilter(), trigger);
  }

  protected revalidate() {
    if (document.visibilityState !== 'visible' || this.inFlight || !this.mayRead()) {
      return;
    }

    if (this.outcome() === 'idle' && this.response()) {
      this.refresh();
    }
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

  protected link(item: AccessAttentionItem) {
    return accessResolutionLink(item.action, item.itemId, item.itemKind);
  }

  protected utc(value: string | null) {
    return formatUtcExact(value, this.language());
  }

  protected ist(value: string | null) {
    return formatIstExact(value, this.language());
  }

  protected trackItem(item: AccessAttentionItem) {
    return `${item.itemKind}:${item.subKind}:${item.itemId}:${item.shopId ?? ''}:${item.affiliationId ?? ''}`;
  }

  protected actionKey(kind: AccessAttentionAction['kind']) {
    return `accessAttention.action.${kind}`;
  }

  protected countFor(kind: AccessAttentionKind, page: AccessAttentionResponse): number {
    return accessAttentionCount(kind, page);
  }

  private draftFilter(): AccessAttentionFilter | null {
    const rawAccount = this.accountInput().trim().toLowerCase();
    if (rawAccount !== '' && !uuid.test(rawAccount)) {
      return null;
    }

    const ending = parseAccessWindow(this.showEndingWindow() ? this.endingWindowInput() : '');
    const ackAge = parseAccessWindow(this.showAckWindow() ? this.ackAgeInput() : '');
    if (ending === 'invalid' || ackAge === 'invalid') {
      return null;
    }

    const kind = this.selectedKind();
    return {
      accountId: rawAccount === '' ? null : rawAccount,
      kind: kind === 'All' ? null : kind,
      endingWithinMinutes: ending,
      ackAgeMinutes: ackAge,
    };
  }

  private load(filter: AccessAttentionFilter | null, trigger?: HTMLElement) {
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

  private async read(generation: number, filter: AccessAttentionFilter, after: string | null, trigger?: HTMLElement) {
    if (!after) {
      this.outcome.set('loading');
    }

    this.inFlight = true;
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
      if (generation === this.generation) {
        this.inFlight = false;
        if (after) {
          this.loadingMore.set(false);
        }
      }

      done();
    }
  }

  private manageFocus(
    trigger: HTMLElement | undefined,
    target: { readonly kind: 'row'; readonly index: number } | { readonly kind: 'retry' } | { readonly kind: 'results' },
  ) {
    restoreAttentionFocus(this.host.nativeElement, this.injector, trigger, {
      row: '[data-testid="access-attention-row"]',
      retry: '[data-testid="access-attention-retry"]',
      resultCount: '[data-testid="access-attention-result-count"]',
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
    this.inFlight = false;
  }
}
