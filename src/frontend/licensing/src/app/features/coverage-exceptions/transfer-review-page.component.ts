import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { formatIstExact } from '../accounts/account-status-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import { normalizeReviewReason } from './coverage-exception-api.service';
import { buildCoverageTabs } from './coverage-tabs';
import {
  translateTransferConsentPurpose, translateTransferConsentStatus, translateTransferReason, translateTransferState,
} from './coverage-resolution-codes';
import {
  TransferDrafts, TransferReviewApi, type TransferCommand, type TransferReceipt, type TransferReview,
  type TransferSummary,
} from './transfer-review-api';

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

@Component({
  selector: 'adm-transfer-review',
  imports: [
    WorkspaceHeaderComponent, WorkspaceTabsComponent, AdminRecordPickerComponent,
    IbButtonDirective, LucideRefreshCw, RouterLink, TranslocoPipe, ZonedInstantComponent,
  ],
  templateUrl: './transfer-review-page.component.html',
  styleUrls: ['../form-page.css', './transfer-review-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TransferReviewPageComponent {
  private readonly api = inject(TransferReviewApi);
  private readonly drafts = inject(TransferDrafts);
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  private readonly params = toSignal(this.route.paramMap, { initialValue: this.route.snapshot.paramMap });
  private readonly query = toSignal(this.route.queryParamMap, { initialValue: this.route.snapshot.queryParamMap });

  protected readonly account = computed(() => this.params().get('accountId') ?? '');
  protected readonly id = computed(() => this.query().get('transfer') ?? '');
  protected readonly accountInput = signal('');
  protected readonly allowed = computed(() => this.session.capabilities().includes('licensing-manager'));
  protected readonly items = signal<TransferSummary[]>([]);
  protected readonly review = signal<TransferReview | null>(null);
  protected readonly pending = signal<TransferCommand | null>(null);
  protected readonly receipt = signal<TransferReceipt | null>(null);
  protected readonly error = signal('');
  protected readonly reauthenticate = signal(false);
  protected readonly errorText = computed(() => {
    this.language();
    return this.error().startsWith('resolution.') ? this.transloco.translate(this.error()) : this.error();
  });
  protected readonly reason = signal('');
  protected readonly confirmed = signal(false);
  protected readonly language = injectAdminLanguage();
  protected readonly busy = signal(false);
  protected readonly instant = (value: string | null) => formatIstExact(value, this.language());

  protected readonly backQueryParams = computed(() => {
    const acc = this.account();
    return acc ? { account: acc } : null;
  });
  protected readonly mfaSignInQuery = computed(() => {
    const acc = this.account();
    const transferId = this.id();
    const returnTo = acc
      ? `/accounts/${encodeURIComponent(acc)}/coverage-transfers${transferId ? `?transfer=${encodeURIComponent(transferId)}` : ''}`
      : '/accounts';
    return { returnTo };
  });
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly subTabs = computed(() => {
    this.tabTranslations();
    return buildCoverageTabs(this.transloco, this.account(), true);
  });

  protected readonly canApprove = computed(() =>
    !!this.review() && !this.review()?.blocker && !this.review()?.approvalState
    && !this.pending() && !this.receipt() && !this.busy() && this.confirmed()
    && !!normalizeReviewReason(this.reason()),
  );

  private revision = 0;
  private generation = 0;

  constructor() {
    effect((onCleanup) => {
      const account = this.account();
      const id = this.id();
      const admin = this.session.adminId();
      const session = this.session.sessionId();
      const allowed = this.allowed();
      const generation = ++this.generation;
      onCleanup(() => {
        this.generation++;
      });
      untracked(() => {
        this.reset();
        this.accountInput.set(account);
        if (allowed && admin && session && account) {
          void this.load(generation, admin, session, account, id);
        }
      });
    });
  }

  protected stateLabel(value: string | null | undefined): string {
    this.language();
    return translateTransferState(this.transloco, value);
  }

  protected reasonLabel(value: string | null | undefined): string {
    this.language();
    return translateTransferReason(this.transloco, value);
  }

  protected consentPurposeLabel(value: string | null | undefined): string {
    this.language();
    return translateTransferConsentPurpose(this.transloco, value);
  }

  protected consentStatusLabel(value: string | null | undefined): string {
    this.language();
    return translateTransferConsentStatus(this.transloco, value);
  }

  protected changeAccount(value: string): void {
    this.accountInput.set(value);
  }

  protected loadAccount(event: Event): void {
    event.preventDefault();
    const clean = this.accountInput().trim().toLowerCase();
    if (!UUID_RE.test(clean)) {
      this.error.set('resolution.coverageExceptions.errors.accountInvalid');
      return;
    }
    void this.router.navigate(['/accounts', clean, 'coverage-transfers']);
  }

  protected refresh(): void {
    const account = this.account();
    const admin = this.session.adminId();
    const session = this.session.sessionId();
    if (!this.allowed() || !admin || !session || !account || this.busy()) {
      return;
    }
    const generation = ++this.generation;
    this.reauthenticate.set(false);
    this.error.set('');
    void this.load(generation, admin, session, account, this.id());
  }

  private submissionScope() {
    const admin = this.session.adminId();
    const session = this.session.sessionId();
    const account = this.account();
    const id = this.id();
    if (!this.allowed() || this.busy() || !admin || !session || !id) return null;
    return { admin, session, account, id };
  }

  protected async submit(mode: 'approve' | 'lookup' | 'retry'): Promise<void> {
    const submission = this.submissionScope();
    if (!submission) return;
    const { admin, session, account, id } = submission;
    const gen = this.generation;
    const scope = { admin, account, order: id };
    const current = () =>
      gen === this.generation && account === this.account() && id === this.id()
      && admin === this.session.adminId() && session === this.session.sessionId() && this.allowed();
    const canApprove = this.canApprove();
    this.busy.set(true);
    this.error.set('');
    this.reauthenticate.set(false);
    try {
      let command = this.pending();
      if (mode === 'approve') {
        const p = this.review();
        if (!canApprove || !p) return;
        const operationKey = crypto.randomUUID();
        const draft = await this.drafts.claim(scope, this.revision, {
          operationKey, reason: this.reason().trim(), expectedReviewDigest: p.reviewDigest,
          treatment: p.treatment, cutoverAt: p.cutoverAt, paidThroughAt: p.sourcePaidThroughAt,
          acknowledgedAllocation: true, acknowledgedPermitsAndUnknownQueues: true,
          acknowledgedHistoricalBillsStay: true,
        });
        if (!current()) return;
        command = this.recordClaim(draft.pending, operationKey);
      }
      if (!command) return;
      const receipt = await this.api.decide(account, id, session, command, mode === 'lookup');
      if (!current()) return;
      this.receipt.set(receipt);
      if (receipt.state === 'Applied' || receipt.state === 'NeedsReview') {
        await this.drafts.settle(scope, command.operationKey);
        if (current()) this.pending.set(null);
      }
    } catch (e) {
      if (!current()) return;
      this.showSubmissionError(e);
    } finally {
      if (current()) this.busy.set(false);
    }
  }

  private recordClaim(pending: TransferCommand | null | undefined, operationKey: string): TransferCommand | null {
    const command = pending ?? null;
    this.pending.set(command);
    return command?.operationKey === operationKey ? command : null;
  }

  private showSubmissionError(e: unknown): void {
    const code = e instanceof HttpErrorResponse ? problemCode(e.error) : null;
    this.reauthenticate.set(code === 'Coverage.ExceptionRecentMfaRequired');
    this.error.set(
      code === 'Coverage.ExceptionRecentMfaRequired' ? 'resolution.coverageTransfers.errors.recentMfa'
        : code === 'Coverage.TransferChanged' ? 'resolution.coverageTransfers.errors.changed'
          : 'resolution.coverageTransfers.errors.unconfirmed',
    );
  }

  private reset(): void {
    this.items.set([]);
    this.review.set(null);
    this.pending.set(null);
    this.receipt.set(null);
    this.error.set('');
    this.reauthenticate.set(false);
    this.reason.set('');
    this.confirmed.set(false);
    this.busy.set(false);
  }

  private async load(gen: number, admin: string, session: string, account: string, id: string): Promise<void> {
    this.busy.set(true);
    try {
      if (id) {
        const draft = await this.drafts.read({ admin, account, order: id });
        if (gen !== this.generation) return;
        this.pending.set(draft.pending ?? null);
        this.revision = draft.revision;
      }
      const [rows, review] = await Promise.allSettled([
        this.api.list(account, session),
        id ? this.api.preview(account, id, session) : Promise.resolve(null),
      ]);
      if (gen !== this.generation) return;
      if (rows.status === 'fulfilled') this.items.set(rows.value);
      if (review.status === 'fulfilled') this.review.set(review.value);
      if (review.status === 'rejected') this.error.set('resolution.coverageTransfers.errors.loadFailed');
      else if (rows.status === 'rejected') this.error.set('resolution.coverageTransfers.errors.listFailed');
    } catch {
      if (gen === this.generation) this.error.set('resolution.coverageTransfers.errors.loadFailed');
    } finally {
      if (gen === this.generation) this.busy.set(false);
    }
  }
}
