import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy, Component, DestroyRef, ElementRef, Injector, PendingTasks,
  computed, effect, inject, signal, untracked, viewChild,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective, IbKbdComponent, IbShortcutRegistryService, IbTagComponent } from '@intelibill/ui';
import { TranslocoDirective, TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowRight, LucideRefreshCw } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { injectFinanceUpdates } from '../../core/live/admin-finance-live';
import { readVisibleFinancePages } from '../../core/live/visible-finance-pages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import { injectRowDescriptors } from '../lookups/row-descriptors';
import { formatPaiseText, formatUtcIn } from '../reports/billing-money-report-api.service';
import { restoreAttentionFocus } from './attention-focus';
import {
  type AttentionOutcome, attentionAuthorityKey, attentionTabRoute, attentionUuid, buildAttentionTabs,
  financeStatusTone, mapAttentionOutcome, normalizeAttentionAccount, registerAttentionShortcuts,
} from './attention-helpers';
import {
  FinanceAttentionApi, type FinanceAttentionAction, type FinanceAttentionFilter, type FinanceAttentionItem,
  type FinanceAttentionKind, type FinanceAttentionResponse, financeAttentionKinds, resolutionLink,
} from './finance-attention-api.service';
import { describeInvoiceTarget } from './invoice-target-duration';

type KindOption = 'All' | FinanceAttentionKind;

@Component({
  selector: 'adm-finance-attention-page',
  imports: [
    AdminRecordPickerComponent, IbButtonDirective, IbKbdComponent, IbTagComponent, LucideArrowRight,
    LucideRefreshCw, RouterLink, TranslocoDirective, TranslocoPipe, WorkspaceHeaderComponent, WorkspaceTabsComponent,
  ],
  templateUrl: './finance-attention-page.component.html',
  styleUrls: ['../form-page.css', './finance-attention-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinanceAttentionPageComponent {
  private readonly updates = injectFinanceUpdates();
  private readonly api = inject(FinanceAttentionApi);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly tasks = inject(PendingTasks);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private readonly accountField = viewChild<AdminRecordPickerComponent>('accountField');

  protected readonly kindOptions: readonly KindOption[] = ['All', ...financeAttentionKinds];
  protected readonly language = injectAdminLanguage();
  protected readonly accountInput = signal(normalizeAttentionAccount(this.route?.snapshot?.queryParamMap?.get('account')));
  protected readonly selectedKind = signal<KindOption>('All');
  protected readonly activeFilter = signal<FinanceAttentionFilter | null>(null);
  protected readonly response = signal<FinanceAttentionResponse | null>(null);
  protected readonly items = signal<readonly FinanceAttentionItem[]>([]);
  protected readonly descriptor = injectRowDescriptors('finance-attention', this.items);
  protected readonly outcome = signal<AttentionOutcome>('idle');
  protected readonly loadingMore = signal(false);
  protected readonly statusTone = financeStatusTone;

  protected readonly mayRead = computed(
    () => this.session.state() === 'authenticated' && this.session.capabilities().includes('billing') && !this.updates().denied,
  );
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly attentionTabs = computed(() => {
    this.tabTranslations();
    return buildAttentionTabs(this.session.capabilities(), (key) => this.transloco.translate(key));
  });
  private readonly authority = computed(() => attentionAuthorityKey(this.session, this.mayRead()));
  protected readonly invoiceTarget = computed(() => {
    const policy = this.response()?.invoiceIssuancePolicy;
    if (!policy || policy.status === 'NotConfigured') return null;
    return policy.status === 'Configured'
      ? describeInvoiceTarget(policy.targetDuration, this.language())
      : { kind: 'invalid' as const };
  });
  private generation = 0;

  constructor() {
    effect(() => {
      this.authority();
      untracked(() => this.load(this.activeFilter() ?? this.draftFilter()));
    });
    effect(() => {
      const event = this.updates();
      if (event.version && !event.denied) untracked(() => void this.refreshVisible());
    });
    registerAttentionShortcuts(
      this.shortcuts,
      this.destroyRef,
      'finance-attention',
      {
        group: this.transloco.translate('financeAttention.title'),
        account: this.transloco.translate('financeAttention.account'),
        refresh: this.transloco.translate('financeAttention.refresh'),
      },
      { focusAccount: () => this.accountField()?.focus(), refresh: () => this.refresh() },
    );
    this.destroyRef.onDestroy(() => this.generation++);
  }

  protected openAttentionTab(tabId: string): void {
    if (tabId === 'finance' || !this.router) return;
    const account = normalizeAttentionAccount(this.accountInput());
    void this.router.navigate([attentionTabRoute(tabId)], { queryParams: account ? { account } : {} });
  }

  protected selectKind(option: KindOption): void {
    if (this.selectedKind() === option) return;
    this.selectedKind.set(option);
    this.load(this.draftFilter());
  }

  protected apply(event: Event): void {
    event.preventDefault();
    this.load(this.draftFilter());
  }

  protected refresh(): void {
    this.load(this.activeFilter() ?? this.draftFilter());
  }

  protected retry(trigger?: HTMLElement): void {
    this.load(this.activeFilter() ?? this.draftFilter(), trigger);
  }

  protected more(trigger?: HTMLElement): void {
    const filter = this.activeFilter();
    const after = this.response()?.nextCursor ?? null;
    if (!filter || !after || this.loadingMore()) return;
    this.loadingMore.set(true);
    void this.read(this.generation, filter, after, trigger);
  }

  protected link(action: FinanceAttentionAction) {
    return resolutionLink(action);
  }

  protected paise(value: string): string {
    return formatPaiseText(value, this.language());
  }

  protected utc(value: string | null): string | null {
    return formatUtcIn(value, this.language());
  }

  protected statusKey(status: string): string {
    return `financeAttention.status.${status}`;
  }

  protected actionKey(kind: FinanceAttentionAction['kind']): string {
    return `financeAttention.action.${kind}`;
  }

  private async refreshVisible(): Promise<void> {
    const filter = this.activeFilter();
    if (!filter || !this.mayRead()) return;
    const generation = ++this.generation;
    const current = () => this.generation === generation && this.mayRead();
    this.loadingMore.set(false);
    try {
      const rows = await readVisibleFinancePages<FinanceAttentionResponse>(
        this.items().length,
        (after) => firstValueFrom(this.api.read(filter, after)),
        current,
      );
      if (rows && current()) {
        this.response.set(rows.page);
        this.items.set(rows.items);
        this.outcome.set('idle');
      }
    } catch (error: unknown) {
      if (current()) this.refuse(error instanceof HttpErrorResponse ? error.status : 0);
    }
  }

  private draftFilter(): FinanceAttentionFilter | null {
    const rawAccount = this.accountInput().trim().toLowerCase();
    if (rawAccount !== '' && !attentionUuid.test(rawAccount)) return null;
    const kind = this.selectedKind();
    return { accountId: rawAccount === '' ? null : rawAccount, kind: kind === 'All' ? null : kind };
  }

  private load(filter: FinanceAttentionFilter | null, trigger?: HTMLElement): void {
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

  private async read(
    generation: number,
    filter: FinanceAttentionFilter,
    after: string | null,
    trigger?: HTMLElement,
  ): Promise<void> {
    if (!after) this.outcome.set('loading');
    const done = this.tasks.add();
    try {
      const page = await firstValueFrom(this.api.read(filter, after));
      if (this.stalePage(generation, after)) return;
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
      if (after && generation === this.generation) this.loadingMore.set(false);
      done();
    }
  }

  private stalePage(generation: number, after: string | null): boolean {
    return generation !== this.generation || (this.response()?.nextCursor ?? null) !== after;
  }

  private manageFocus(
    trigger: HTMLElement | undefined,
    target: { readonly kind: 'row'; readonly index: number } | { readonly kind: 'retry' } | { readonly kind: 'results' },
  ): void {
    restoreAttentionFocus(
      this.host.nativeElement,
      this.injector,
      trigger,
      {
        row: '[data-testid="attention-row"]',
        retry: '[data-testid="attention-retry"]',
        resultCount: '[data-testid="attention-result-count"]',
      },
      target,
    );
  }

  private refuse(status: number): void {
    this.generation++;
    this.clear();
    this.outcome.set(mapAttentionOutcome(status));
  }

  private clear(): void {
    this.response.set(null);
    this.items.set([]);
    this.loadingMore.set(false);
  }
}
