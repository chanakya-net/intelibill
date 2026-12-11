import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import { buildCoverageTabs, COVERAGE_RELEASING_CODES, COVERAGE_UUID_RE } from './coverage-tabs';
import {
  CoverageExceptionApi, coverageExceptionErrorKey, normalizeReviewReason, type ApproveCoverageExceptionCommand,
  type CoverageExceptionApproval, type CoverageExceptionPreview, type CoverageExceptionSummary,
} from './coverage-exception-api.service';
import { CoverageExceptionDrafts } from './coverage-exception-drafts';
import {
  collectExceptionBlockingCodes, translateExceptionActivation, translateExceptionConsent,
  translateExceptionDisposition, translateExceptionReason, translateExceptionState,
} from './coverage-resolution-codes';

interface RunScope {
  readonly admin: string;
  readonly session: string;
  readonly account: string;
  readonly exceptionId: string;
  readonly current: () => boolean;
}

@Component({
  selector: 'adm-coverage-exception-page',
  imports: [
    WorkspaceHeaderComponent, WorkspaceTabsComponent, AdminRecordPickerComponent,
    IbButtonDirective, LucideRefreshCw, RouterLink, TranslocoPipe, ZonedInstantComponent,
  ],
  templateUrl: './coverage-exception-page.component.html',
  styleUrls: ['../form-page.css', './coverage-exception-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CoverageExceptionPageComponent {
  private readonly api = inject(CoverageExceptionApi);
  private readonly drafts = inject(CoverageExceptionDrafts);
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  private readonly params = toSignal(this.route.paramMap, { initialValue: this.route.snapshot.paramMap });
  private readonly query = toSignal(this.route.queryParamMap, { initialValue: this.route.snapshot.queryParamMap });

  protected readonly allowed = computed(() => this.session.capabilities().includes('licensing-manager'));
  protected readonly accountInput = signal('');
  protected readonly account = signal('');
  protected readonly selectedId = signal('');
  protected readonly items = signal<readonly CoverageExceptionSummary[]>([]);
  protected readonly preview = signal<CoverageExceptionPreview | null>(null);
  protected readonly pending = signal<ApproveCoverageExceptionCommand | null>(null);
  protected readonly receipt = signal<CoverageExceptionApproval | null>(null);
  protected readonly reason = signal('');
  protected readonly confirmed = signal(false);
  protected readonly busy = signal(false);
  protected readonly language = injectAdminLanguage();
  protected readonly error = signal('');
  protected readonly errorText = computed(() => {
    this.language();
    return this.error().startsWith('resolution.') ? this.transloco.translate(this.error()) : this.error();
  });
  protected readonly reauthenticate = signal(false);
  protected readonly backQueryParams = computed(() => (this.account() ? { account: this.account() } : null));
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly subTabs = computed(() => {
    this.tabTranslations();
    return buildCoverageTabs(this.transloco, this.account());
  });
  protected readonly canSubmit = computed(() =>
    !!this.preview()?.canApprove && !this.pending() && !this.busy()
    && !!normalizeReviewReason(this.reason()) && this.confirmed(),
  );

  private generation = 0;
  private revision = 0;

  constructor() {
    effect(() => {
      const fromParam = this.params().get('accountId') ?? this.query().get('account') ?? '';
      const fromException = this.query().get('exception') ?? '';
      this.session.adminId();
      this.session.sessionId();
      this.allowed();
      untracked(() => this.init(fromParam, fromException));
    });
    inject(DestroyRef).onDestroy(() => this.generation++);
  }

  protected changeAccount(id: string): void {
    if (id === this.accountInput()) return;
    this.generation++;
    this.busy.set(false);
    this.accountInput.set(id);
    this.account.set('');
    this.selectedId.set('');
    this.items.set([]);
    this.clearDetail();
    this.error.set('');
    this.reauthenticate.set(false);
  }

  protected lookup(event: Event): void {
    event.preventDefault();
    const clean = this.accountInput().trim().toLowerCase();
    if (!COVERAGE_UUID_RE.test(clean)) {
      this.error.set('resolution.coverageExceptions.errors.accountInvalid');
      return;
    }
    this.account.set(clean);
    this.selectedId.set('');
    this.clearDetail();
    void this.router.navigate(['/accounts', clean, 'coverage-exceptions'], { replaceUrl: true });
    void this.run(clean, '', (scope) => this.loadList(scope));
  }

  protected select(exceptionId: string): void {
    const acc = this.account();
    if (!acc || !COVERAGE_UUID_RE.test(exceptionId)) return;
    this.selectedId.set(exceptionId);
    this.clearDetail();
    void this.run(acc, exceptionId, (scope) => this.loadPreview(scope));
  }

  protected refresh(): void {
    const acc = this.account();
    if (!acc) return;
    const id = this.selectedId();
    void this.run(acc, id, async (scope) => {
      await this.loadList(scope);
      if (id && scope.current()) await this.loadPreview(scope);
    });
  }

  protected editReason(event: Event): void {
    this.reason.set((event.target as HTMLTextAreaElement).value);
  }

  protected toggleConfirm(event: Event): void {
    this.confirmed.set((event.target as HTMLInputElement).checked);
  }

  protected approve(): void {
    const p = this.preview();
    const cleanReason = normalizeReviewReason(this.reason());
    if (!p?.canApprove || !cleanReason || !this.confirmed() || this.pending() || this.busy()) return;
    const command: ApproveCoverageExceptionCommand = {
      operationKey: crypto.randomUUID(), expectedProposalRevision: p.proposalRevision,
      expectedSourceHash: p.sourceHash, expectedTermsDigest: p.termsDigest, expectedGrantVersion: p.grantScopeVersion,
      disposition: p.overlapDisposition, reason: cleanReason,
      acknowledgedPermitsAndUnknownQueues: true, confirmed: true,
    };
    void this.run(p.accountId, p.exceptionId, async (scope) => {
      const draft = await this.drafts.claim(this.draftScope(scope), this.revision, command);
      if (!scope.current()) return;
      this.revision = draft.revision;
      this.pending.set(draft.pending ?? null);
      if (draft.pending?.operationKey === command.operationKey) await this.dispatch(scope, command, false);
    });
  }

  protected resolvePending(lookupOnly: boolean): void {
    const command = this.pending();
    const acc = this.account();
    const id = this.selectedId();
    if (!command || !acc || !id) return;
    void this.run(acc, id, (scope) => this.dispatch(scope, command, lookupOnly));
  }

  protected readonly activationLabel = (v: string) => this.localized(translateExceptionActivation, v);
  protected readonly stateLabel = (v: string) => this.localized(translateExceptionState, v);
  protected readonly consentLabel = (v: string) => this.localized(translateExceptionConsent, v);
  protected readonly dispositionLabel = (v: string) => this.localized(translateExceptionDisposition, v);
  protected readonly reasonLabel = (v: string) => this.localized(translateExceptionReason, v);
  protected readonly blockingCodes = collectExceptionBlockingCodes;

  private localized(translator: (transloco: TranslocoService, value: string) => string, value: string): string {
    this.language();
    return translator(this.transloco, value);
  }

  private init(rawAccount: string, rawException: string): void {
    this.generation++;
    this.busy.set(false);
    this.accountInput.set('');
    this.account.set('');
    this.selectedId.set('');
    this.items.set([]);
    this.clearDetail();
    this.error.set('');
    this.reauthenticate.set(false);
    const cleanAcc = rawAccount.trim().toLowerCase();
    const cleanExc = rawException.trim().toLowerCase();
    if (!COVERAGE_UUID_RE.test(cleanAcc)) return;
    this.accountInput.set(cleanAcc);
    this.account.set(cleanAcc);
    const exc = COVERAGE_UUID_RE.test(cleanExc) ? cleanExc : '';
    this.selectedId.set(exc);
    if (this.allowed()) {
      void this.run(cleanAcc, exc, async (scope) => {
        await this.loadList(scope);
        if (exc && scope.current()) await this.loadPreview(scope);
      });
    }
  }

  private clearDetail(): void {
    this.preview.set(null);
    this.pending.set(null);
    this.receipt.set(null);
    this.reason.set('');
    this.confirmed.set(false);
  }

  private async loadList(scope: RunScope): Promise<void> {
    const listed = await this.api.list(scope.account, scope.session);
    if (scope.current()) this.items.set(listed.items);
  }

  private async loadPreview(scope: RunScope): Promise<void> {
    const draft = await this.drafts.read(this.draftScope(scope));
    if (!scope.current()) return;
    this.revision = draft.revision;
    this.pending.set(draft.pending ?? null);
    const prev = await this.api.preview(scope.account, scope.exceptionId, scope.session);
    if (!scope.current()) return;
    this.preview.set(prev);
    if (prev.approval) this.receipt.set(prev.approval);
  }

  private async dispatch(scope: RunScope, command: ApproveCoverageExceptionCommand, lookupOnly: boolean): Promise<void> {
    let saved: CoverageExceptionApproval;
    try {
      saved = lookupOnly
        ? await this.api.recover(scope.account, scope.exceptionId, command.operationKey, scope.session)
        : await this.api.approve(scope.account, scope.exceptionId, scope.session, command);
    } catch (err) {
      if (scope.current()) await this.handleError(scope, err, !lookupOnly);
      return;
    }
    if (!scope.current()) return;
    if (saved.operationKey !== command.operationKey || saved.adminId !== scope.admin
      || saved.disposition !== command.disposition || saved.reason !== command.reason) {
      throw new Error('Approval response identity does not match frozen command');
    }
    await this.drafts.settle(this.draftScope(scope), command.operationKey);
    if (!scope.current()) return;
    this.revision++;
    this.pending.set(null);
    this.receipt.set(saved);
    this.confirmed.set(false);
    await this.loadPreview(scope);
    if (scope.current()) await this.loadList(scope);
  }

  private async run(account: string, exceptionId: string, work: (scope: RunScope) => Promise<void>): Promise<void> {
    const admin = this.session.adminId();
    const session = this.session.sessionId();
    if (!admin || !session || !this.allowed() || this.busy()) return;
    const gen = this.generation;
    const scope: RunScope = {
      admin, session, account, exceptionId,
      current: () => gen === this.generation && this.allowed() && this.account() === account
        && this.session.adminId() === admin && this.session.sessionId() === session,
    };
    this.busy.set(true);
    this.error.set('');
    this.reauthenticate.set(false);
    try {
      await work(scope);
    }
    catch (err) { if (scope.current()) await this.handleError(scope, err, false); }
    finally { if (scope.current()) this.busy.set(false); }
  }

  private async handleError(scope: RunScope, err: unknown, wasApprovePost: boolean): Promise<void> {
    const code = err instanceof HttpErrorResponse ? problemCode(err.error) : null;
    const pending = this.pending();
    if (wasApprovePost && pending && code && COVERAGE_RELEASING_CODES.has(code)) {
      await this.drafts.settle(this.draftScope(scope), pending.operationKey);
      if (!scope.current()) return;
      this.revision++;
      this.pending.set(null);
      this.confirmed.set(false);
    }
    if (!scope.current()) return;
    this.reauthenticate.set(code === 'Coverage.ExceptionRecentMfaRequired');
    this.error.set(coverageExceptionErrorKey(code, !!this.pending()));
  }

  private draftScope(scope: RunScope) {
    return { admin: scope.admin, account: scope.account, order: scope.exceptionId };
  }
}
