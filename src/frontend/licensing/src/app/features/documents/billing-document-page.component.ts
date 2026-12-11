import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import {
  BillingDocumentApi, invoiceScopeId, type InvoiceList, type InvoicePreview,
  type InvoiceSupersessionPreview, type InvoiceVersion,
} from './billing-document-api.service';
import { BillingDocumentDrafts, type CleanupState } from './billing-document-drafts';
import {
  authorityLossKey, classifyAuthorityLoss, formatInvoiceMoney,
  formatRefusalKey, isRecentMfaRequired, type AuthorityLoss,
} from './billing-document-errors';
import { buildSupersedeIntent, buildUploadIntent, isSupersedeIntent, type InvoiceIntent } from './billing-document-file';
import { buildDocumentBillingTabs, documentBillingTarget, watchInvoiceHistory } from './billing-document-history';
import {
  type DocumentInvocation, type DocumentWorkflowHost, claimAndFinishInvoice, finishInvoiceUpload,
  loadInvoiceHistory, loadOlderInvoices, previewInvoiceCorrection, previewInvoiceUpload,
  refreshStaleInvoiceHistory, runScopedDocumentWork,
} from './billing-document-workflow';

@Component({
  selector: 'adm-billing-document-page',
  imports: [
    AdminRecordPickerComponent, IbButtonDirective, NgTemplateOutlet, RouterLink,
    TranslocoPipe, WorkspaceHeaderComponent, WorkspaceTabsComponent,
  ],
  templateUrl: './billing-document-page.component.html',
  styleUrls: ['../form-page.css', './billing-document-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingDocumentPageComponent {
  private readonly api = inject(BillingDocumentApi);
  private readonly drafts = inject(BillingDocumentDrafts);
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  protected readonly language = injectAdminLanguage();
  private readonly params = toSignal(this.route.queryParamMap);
  private readonly sessionHasBilling = computed(() => this.session.capabilities().includes('billing'));

  protected readonly account = computed(() => invoiceScopeId(this.params()?.get('account') ?? null));
  protected readonly order = computed(() => invoiceScopeId(this.params()?.get('order') ?? null));
  protected readonly authorityLost = signal<'none' | AuthorityLoss>('none');
  protected readonly allowed = computed(() => this.sessionHasBilling() && this.authorityLost() === 'none');
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly billingTabs = computed(() => {
    this.tabTranslations();
    return buildDocumentBillingTabs((key) => this.transloco.translate(key));
  });
  protected readonly view = signal<InvoiceList | null>(null);
  protected readonly versionReferences = computed(() => new Map(this.view()?.documents.map((row) => [row.versionId, row.issuerReference])));
  protected readonly currentDocument = computed(() => this.view()?.documents[0] ?? null);
  protected readonly nextBeforeVersion = computed(() => {
    const last = this.view()?.documents.at(-1);
    return last && last.version > 1 ? last.version : null;
  });
  protected readonly preview = signal<InvoicePreview | null>(null);
  protected readonly correctionPreview = signal<InvoiceSupersessionPreview | null>(null);
  protected readonly draftStarted = signal(false);
  protected readonly correctionDefaults = signal<InvoiceVersion | null>(null);
  protected readonly correcting = computed(() => this.correctionDefaults() !== null);
  protected readonly pending = signal<InvoiceIntent | null>(null);
  protected readonly busy = signal(false);
  protected readonly confirmed = signal(false);
  protected readonly historyStale = signal(false);
  protected readonly confirmedVersion = signal<InvoiceVersion | null>(null);
  protected readonly cleanupKey = signal<string | null>(null);
  protected readonly savedMessage = signal('');
  protected readonly reauthenticate = signal(false);
  protected readonly error = signal('');
  protected readonly errorText = computed(() => {
    this.language();
    return this.error().startsWith('resolution.') ? this.transloco.translate(this.error()) : this.error();
  });
  protected readonly isCorrection = isSupersedeIntent;
  protected readonly money = (amountPaise: number, currency: string) => formatInvoiceMoney(amountPaise, currency, this.language());

  private lastIdentity = '';
  private generation = 0;
  private reviewedBytes: ArrayBuffer | null = null;
  private readonly workflow: DocumentWorkflowHost = {
    api: this.api, drafts: this.drafts, view: this.view, revision: 0, cleanup: null as CleanupState | null,
    setPending: (intent) => this.pending.set(intent), setCleanupKey: (key) => this.cleanupKey.set(key),
    setConfirmedVersion: (version) => this.confirmedVersion.set(version), setSavedMessage: (key) => this.savedMessage.set(key),
    setError: (key) => this.error.set(key), setReauthenticate: (value) => this.reauthenticate.set(value),
    setPreview: (bytes, preview) => this.storePreview(bytes, preview, false),
    setCorrectionPreview: (bytes, preview) => this.storePreview(bytes, preview, true),
    clearPreview: () => this.clearPreview(), invalidateView: () => this.invalidateView(),
    applyHistory: (view) => this.applyHistory(view), applyAuthorityLoss: (error) => this.applyAuthorityLoss(error),
  };

  constructor() {
    effect(() => {
      const admin = this.session.adminId();
      const sid = this.session.sessionId();
      const hasBilling = this.sessionHasBilling();
      const identity = `${admin ?? ''}|${sid ?? ''}|${hasBilling}`;
      this.account();
      this.order();
      untracked(() => this.syncScope(identity, Boolean(admin && sid && hasBilling), Boolean(!admin && !sid)));
    });
    watchInvoiceHistory(
      this.account, this.order, this.busy, this.allowed, this.view,
      {
        predecessorChanged: () => this.clearPreview(),
        denied: () => this.loseAuthority('capability'),
        readError: (error) => this.applyAuthorityLoss(error),
      },
    );
    inject(DestroyRef).onDestroy(() => this.generation++);
  }

  protected openBillingTab(tabId: string): void {
    if (tabId === 'documents') return;
    const { route, queryParams } = documentBillingTarget(tabId, this.account(), this.order());
    void this.router.navigate([route], { queryParams });
  }

  protected selectAccount(account: string): void {
    if (account !== this.account()) {
      void this.router.navigate([], { relativeTo: this.route, queryParams: { account } });
    }
  }

  protected search(accountInput: string, orderInput: string) {
    const account = invoiceScopeId(accountInput);
    const order = invoiceScopeId(orderInput);
    if (!account || !order) {
      this.error.set('resolution.documents.errors.idsInvalid');
      return;
    }
    if (this.account() === account && this.order() === order) {
      if (this.historyStale()) this.refreshHistory();
      else this.restore();
    } else {
      void this.router.navigate([], { relativeTo: this.route, queryParams: { account, order } });
    }
  }

  protected clearPreview() {
    this.reviewedBytes = null;
    for (const sig of [this.preview, this.correctionPreview]) sig.set(null);
    this.confirmed.set(false);
  }

  protected startCorrection() {
    if (!this.currentDocument() || this.pending()) return;
    this.clearPreview();
    this.savedMessage.set('');
    this.correctionDefaults.set(this.currentDocument());
  }

  protected cancelCorrection() {
    this.clearPreview();
    this.correctionDefaults.set(null);
    this.draftStarted.set(false);
  }

  protected review(event: Event, file: File | null) {
    event.preventDefault();
    this.draftStarted.set(true);
    const target = this.currentDocument();
    if (target) {
      if (this.pending()) return;
      this.clearPreview();
      void this.run((scope) => previewInvoiceCorrection(this.workflow, scope, target.versionId, file, event.target as HTMLFormElement));
      return;
    }
    if (this.view()?.documents.length !== 0 || this.pending()) return;
    this.clearPreview();
    void this.run((scope) => previewInvoiceUpload(this.workflow, scope, file, event.target as HTMLFormElement));
  }

  protected attach() {
    const preview = this.preview();
    const bytes = this.reviewedBytes;
    if (!preview || !bytes || !this.confirmed() || this.view()?.documents.length !== 0 || this.pending()) return;
    const command = buildUploadIntent(preview.metadata, preview.previewDigest, bytes);
    void this.run((scope) => claimAndFinishInvoice(this.workflow, scope, command));
  }

  protected supersede() {
    const preview = this.correctionPreview();
    const current = this.currentDocument();
    const bytes = this.reviewedBytes;
    if (!preview || !current || !bytes || !this.confirmed() || this.pending()) return;
    const command = buildSupersedeIntent(
      preview.metadata, preview.previewDigest, bytes,
      { id: preview.supersedesVersionId, version: preview.supersedesVersion, reference: current.issuerReference },
      preview.reason,
    );
    void this.run((scope) => claimAndFinishInvoice(this.workflow, scope, command));
  }

  protected loadOlder() {
    const before = this.nextBeforeVersion();
    if (before === null) return;
    void this.run((scope) =>
      loadOlderInvoices(this.workflow, scope, before, () => this.nextBeforeVersion(), (docs) =>
        this.view.update((existing) => existing && { ...existing, documents: [...existing.documents, ...docs] }),
      ),
    );
  }

  protected recover(lookup: boolean) {
    const intent = this.pending();
    if (intent) void this.run((scope) => finishInvoiceUpload(this.workflow, scope, intent, lookup));
  }

  protected refreshHistory() {
    if (this.historyStale()) void this.run((scope) => refreshStaleInvoiceHistory(this.workflow, scope));
  }

  private storePreview(bytes: ArrayBuffer, preview: InvoicePreview | InvoiceSupersessionPreview, correction: boolean) {
    this.reviewedBytes = bytes;
    if (correction) this.correctionPreview.set(preview as InvoiceSupersessionPreview);
    else this.preview.set(preview as InvoicePreview);
  }

  private syncScope(identity: string, hasLiveBilling: boolean, signedOut: boolean) {
    if (identity !== this.lastIdentity) {
      this.lastIdentity = identity;
      if (hasLiveBilling) {
        this.authorityLost.set('none');
      } else if (this.authorityLost() === 'session' && signedOut) {
        this.generation++;
        this.clearProtectedDisplay();
        this.busy.set(false);
        return;
      }
    }
    if (this.authorityLost() === 'none') this.restore();
  }

  private restore() {
    this.generation++;
    this.clearProtectedDisplay();
    this.error.set('');
    for (const flag of [this.reauthenticate, this.busy]) flag.set(false);
    void this.run((scope) => loadInvoiceHistory(this.workflow, scope));
  }

  private clearProtectedDisplay() {
    this.invalidateView();
    this.historyStale.set(false);
    this.workflow.cleanup = null;
    for (const sig of [this.pending, this.cleanupKey]) sig.set(null);
  }

  private applyHistory(view: InvoiceList) {
    this.view.set(view);
    this.historyStale.set(false);
    this.confirmedVersion.set(null);
  }

  private invalidateView() {
    this.clearPreview();
    for (const sig of [this.correctionDefaults, this.confirmedVersion, this.view]) sig.set(null);
    this.draftStarted.set(false);
    this.savedMessage.set('');
    this.historyStale.set(true);
  }

  private applyAuthorityLoss(error: unknown) {
    const loss = classifyAuthorityLoss(error);
    if (loss) this.loseAuthority(loss);
    return Boolean(loss);
  }

  private loseAuthority(loss: AuthorityLoss) {
    this.generation++;
    this.clearProtectedDisplay();
    this.busy.set(false);
    this.authorityLost.set(loss);
    this.reauthenticate.set(loss === 'session');
    this.error.set(authorityLossKey(loss));
    if (loss === 'session' && typeof this.session.settle === 'function') this.session.settle('ended');
  }

  private run(work: (scope: DocumentInvocation) => Promise<void>) {
    return runScopedDocumentWork(
      {
        admin: this.session.adminId(), session: this.session.sessionId(), account: this.account(), order: this.order(),
        allowed: () => this.allowed(), busy: () => this.busy(), generation: () => this.generation,
        currentAdmin: () => this.session.adminId(), currentSession: () => this.session.sessionId(),
        currentAccount: () => this.account(), currentOrder: () => this.order(),
        setBusy: (v) => this.busy.set(v), setError: (v) => this.error.set(v), setReauthenticate: (v) => this.reauthenticate.set(v),
        onError: (error) => {
          if (this.applyAuthorityLoss(error)) return;
          const recentMfa = isRecentMfaRequired(error);
          this.reauthenticate.set(recentMfa);
          this.error.set(formatRefusalKey(error, Boolean(this.pending()), recentMfa));
        },
      },
      work,
    );
  }
}
