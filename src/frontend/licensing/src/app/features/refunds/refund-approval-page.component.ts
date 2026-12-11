import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { formatIstExact } from '../accounts/account-status-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import {
  accessDispositionLabel, approvedAmountLabel, canonicalAccountId, normalizeRefundIntakeReason,
  providerOutcomeLabel, refundOutcomeMeta, RefundIntakeApi, type RefundIntakeItem,
} from '../payments/refunds/refund-intake-api.service';
import {
  RefundApprovalApi, type ApproveRefundCommand, type RefundApprovalPreview,
  type RefundApprovalReceipt, type RefundPreviewInput, type RefundTreatment,
} from './refund-approval-api.service';
import { RefundApprovalDrafts } from './refund-approval-drafts';
import {
  applyApprovalResult, assertMatchingRefundPreview, assertMatchingRefundReceipt, buildApproveRefundCommand,
  buildRefundBillingTabs, effectiveInstant, parseRupees, refusalDescriptor, refundApprovedAmountKey,
  refundBillingTarget, refundOutcomeKey, RELEASING_REFUSALS, TREATMENT_CHOICES, type RefundRefusalKey,
} from './refund-approval-form';

interface Invocation {
  readonly admin: string;
  readonly account: string;
  readonly request: string;
  readonly session: string;
  readonly current: () => boolean;
}

@Component({
  selector: 'adm-refund-approval-page',
  imports: [IbButtonDirective, LucideRefreshCw, RouterLink, TranslocoPipe, WorkspaceHeaderComponent, WorkspaceTabsComponent],
  templateUrl: './refund-approval-page.component.html',
  styleUrls: ['../form-page.css', './refund-approval-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RefundApprovalPageComponent {
  private readonly api = inject(RefundApprovalApi);
  private readonly intake = inject(RefundIntakeApi);
  private readonly drafts = inject(RefundApprovalDrafts);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly account = computed(() => canonicalAccountId(this.params()?.get('account') ?? '') ?? '');
  protected readonly request = computed(() => canonicalAccountId(this.params()?.get('request') ?? '') ?? '');
  protected readonly allowed = computed(() => this.session.capabilities().includes('billing'));
  protected readonly language = injectAdminLanguage();
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly billingTabs = computed(() => {
    this.tabTranslations();
    return buildRefundBillingTabs((key) => this.transloco.translate(key));
  });
  protected readonly item = signal<RefundIntakeItem | null>(null);
  protected readonly loaded = signal(false);
  protected readonly pending = signal<ApproveRefundCommand | null>(null);
  protected readonly preview = signal<RefundApprovalPreview | null>(null);
  protected readonly receipt = signal<RefundApprovalReceipt | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<(RefundRefusalKey & { readonly remainingPaise?: number | null }) | null>(null);
  protected readonly errorText = computed(() => {
    this.language();
    const issue = this.error();
    if (!issue) return '';
    const params = issue.reasonKey ? { reason: this.transloco.translate(issue.reasonKey) } : undefined;
    const base = this.transloco.translate(issue.key, params);
    const remaining = issue.remainingPaise;
    if (remaining === undefined || remaining === null) return base;
    return `${base} ${this.transloco.translate('resolution.refunds.remainingRefundable', { amount: this.money(remaining) })}`;
  });
  protected readonly reauthenticate = signal(false);
  protected readonly amount = signal('');
  protected readonly reason = signal('');
  protected readonly treatment = signal<RefundTreatment | ''>('');
  protected readonly effective = signal('');
  protected readonly confirmed = signal(false);
  protected readonly choices = TREATMENT_CHOICES;
  protected readonly instant = (value: string | null) => formatIstExact(value, this.language());
  protected readonly money = (paise: number) =>
    new Intl.NumberFormat(this.language(), { style: 'currency', currency: 'INR' }).format(paise / 100);
  protected readonly outcomeLabel = (item: RefundIntakeItem) => this.translateOr(refundOutcomeKey(item), refundOutcomeMeta(item).label);
  protected readonly approvedLabel = (item: RefundIntakeItem) =>
    this.translateOr(refundApprovedAmountKey(item), approvedAmountLabel(item));
  protected readonly providerLabel = (item: RefundIntakeItem) => {
    const state = item.providerState;
    return state ? this.translateOr(`resolution.refunds.providerStates.${state}`, providerOutcomeLabel(state)) : '';
  };
  protected readonly accessLabel = (disposition: RefundIntakeItem['accessDisposition']) =>
    this.translateOr(`resolution.refunds.accessDispositions.${disposition ?? 'Applied'}`, accessDispositionLabel(disposition));
  protected readonly treatmentLabel = (treatment: RefundTreatment) =>
    TREATMENT_CHOICES.find((choice) => choice.value === treatment)?.label ?? treatment;
  protected readonly input = computed<RefundPreviewInput | null>(() => {
    const amountPaise = parseRupees(this.amount());
    const treatment = this.treatment();
    const effectiveAt = treatment === 'Preserve' ? null : effectiveInstant(this.effective());
    if (!amountPaise || !treatment || !normalizeRefundIntakeReason(this.reason())) return null;
    return treatment !== 'Preserve' && !effectiveAt ? null : { amountPaise, treatment, effectiveAt };
  });
  protected readonly decidable = computed(() => this.item()?.status === 'Requested' && !this.pending() && !this.receipt());
  private generation = 0;
  private revision = 0;

  constructor() {
    effect(() => {
      this.account();
      this.request();
      this.session.adminId();
      this.session.sessionId();
      this.allowed();
      untracked(() => this.restore());
    });
    inject(DestroyRef).onDestroy(() => this.generation++);
  }

  protected openBillingTab(tabId: string): void {
    const { route, queryParams } = refundBillingTarget(tabId, this.account(), this.item()?.orderId ?? '');
    void this.router.navigate([route], { queryParams });
  }

  protected edit(field: 'amount' | 'reason' | 'effective', event: Event) {
    this[field].set((event.target as HTMLInputElement | HTMLTextAreaElement).value);
    this.unreview();
  }

  protected choose(treatment: RefundTreatment) {
    this.treatment.set(treatment);
    this.unreview();
  }

  protected confirm(event: Event) {
    this.confirmed.set((event.target as HTMLInputElement).checked);
  }

  protected review() {
    const input = this.input();
    if (!input || !this.decidable()) return;
    void this.run(async (invocation) => {
      const preview = await this.api.preview(invocation, input);
      if (!invocation.current() || this.input() !== input) return;
      assertMatchingRefundPreview(preview, this.item());
      this.preview.set(preview);
    });
  }

  protected submit() {
    const preview = this.preview();
    const input = this.input();
    const reason = normalizeRefundIntakeReason(this.reason());
    if (!preview || !input || !reason || !this.confirmed() || !this.decidable()) return;
    const command = buildApproveRefundCommand(preview, input, reason);
    void this.run(async (invocation) => {
      const draft = await this.drafts.claim(this.scope(invocation), this.revision, command);
      if (!invocation.current()) return;
      this.revision = draft.revision;
      this.pending.set(draft.pending ?? null);
      if (draft.pending?.operationKey === command.operationKey) await this.send(invocation, command, false);
    });
  }

  protected checkProvider() {
    void this.run(async (invocation) => {
      await this.api.recheck(invocation);
      if (invocation.current()) await this.load(invocation);
    });
  }

  protected refreshOutcome() {
    void this.run((invocation) => this.load(invocation));
  }

  protected resolve(lookup: boolean) {
    const command = this.pending();
    if (command) void this.run((invocation) => this.send(invocation, command, lookup));
  }

  private unreview() {
    this.preview.set(null);
    this.confirmed.set(false);
  }

  private restore() {
    this.generation++;
    for (const cleared of [this.item, this.pending, this.preview, this.receipt, this.error]) cleared.set(null);
    for (const text of [this.amount, this.reason, this.effective]) text.set('');
    this.treatment.set('');
    for (const flag of [this.loaded, this.busy, this.confirmed, this.reauthenticate]) flag.set(false);
    if (this.account() && this.request()) void this.run((invocation) => this.load(invocation));
  }

  private async load(invocation: Invocation) {
    const draft = await this.drafts.read(this.scope(invocation));
    if (!invocation.current()) return;
    this.revision = draft.revision;
    this.pending.set(draft.pending ?? null);
    const listed = await this.intake.list(invocation.account, invocation.session, undefined, invocation.request);
    if (!invocation.current()) return;
    this.item.set(listed.items.find((entry) => entry.refundRequestId === invocation.request) ?? null);
    this.loaded.set(true);
  }

  private async send(invocation: Invocation, command: ApproveRefundCommand, lookup: boolean) {
    let result: RefundApprovalReceipt;
    try {
      result = lookup ? await this.api.recover(invocation, command.operationKey) : await this.api.approve(invocation, command);
    } catch (error) {
      if (invocation.current()) await this.refuse(invocation, error, !lookup);
      return;
    }
    if (!invocation.current()) return;
    assertMatchingRefundReceipt(result, command, this.item(), invocation.admin);
    if (!invocation.current()) return;
    await this.drafts.settle(this.scope(invocation), command.operationKey);
    if (!invocation.current()) return;
    this.revision++;
    this.pending.set(null);
    this.receipt.set(result);
    this.item.update((current) => applyApprovalResult(current, result));
  }

  private scope(invocation: Invocation) {
    return { admin: invocation.admin, account: invocation.account, order: invocation.request };
  }

  private async run(work: (invocation: Invocation) => Promise<void>) {
    const admin = this.session.adminId();
    const session = this.session.sessionId();
    const account = this.account();
    const request = this.request();
    if (!admin || !session || !this.allowed() || this.busy()) return;
    const generation = this.generation;
    const current = () =>
      generation === this.generation && this.allowed() && this.account() === account
      && this.request() === request && this.session.adminId() === admin && this.session.sessionId() === session;
    this.busy.set(true);
    this.error.set(null);
    this.reauthenticate.set(false);
    try {
      await work({ admin, session, account, request, current });
    } catch (error) {
      if (current()) await this.refuse({ admin, session, account, request, current }, error);
    } finally {
      if (current()) this.busy.set(false);
    }
  }

  private async refuse(invocation: Invocation, error: unknown, approvalResponse = false) {
    const code = error instanceof HttpErrorResponse ? problemCode(error.error) : null;
    const pending = this.pending();
    if (approvalResponse && pending && code && RELEASING_REFUSALS.has(code)) {
      try {
        await this.drafts.settle(this.scope(invocation), pending.operationKey);
      } catch {
        if (invocation.current()) this.error.set({ key: 'resolution.refunds.errors.releaseFailed' });
        return;
      }
      if (!invocation.current()) return;
      this.revision++;
      this.pending.set(null);
    }
    if (!invocation.current()) return;
    this.unreview();
    this.reauthenticate.set(code === 'ManualPayment.RecentMfaRequired');
    const remainingPaise = refusalAmount(error, code);
    this.error.set({ ...refusalDescriptor(code, !!this.pending(), !!pending), remainingPaise });
    const currentItem = this.item();
    if (code === 'Refund.AlreadyDecided' && currentItem?.status === 'Requested') this.item.set({ ...currentItem, status: 'Pending' });
  }

  private translateOr(key: string, fallback: string): string {
    this.language();
    const value = this.transloco.translate(key);
    return !value || value === key ? fallback : value;
  }
}

function refusalAmount(error: unknown, code: string | null): number | null {
  const remaining = error instanceof HttpErrorResponse ? error.error?.remainingAmountPaise : null;
  return code === 'Refund.AmountExceedsRemaining' && Number.isSafeInteger(remaining) && remaining >= 0 ? remaining : null;
}
