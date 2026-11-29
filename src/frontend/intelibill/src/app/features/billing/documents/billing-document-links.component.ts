import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { problemCode } from '@intelibill/api';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonDirective } from 'primeng/button';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import { billingDocumentFileName, type BillingDocument } from './billing-document.models';
import { BillingDocumentService } from './billing-document.service';

const ACCOUNT_ACCESS_DENIED = 'Billing.AccountAccessDenied';

async function isAccountAccessDenied(error: unknown): Promise<boolean> {
  if (!(error instanceof HttpErrorResponse) || error.status !== 403) return false;
  if (problemCode(error.error) === ACCOUNT_ACCESS_DENIED) return true;
  if (error.error instanceof Blob) {
    try {
      return problemCode(JSON.parse(await error.error.text())) === ACCOUNT_ACCESS_DENIED;
    } catch {
      return false;
    }
  }
  if (typeof error.error === 'string') {
    try {
      return problemCode(JSON.parse(error.error)) === ACCOUNT_ACCESS_DENIED;
    } catch {
      return false;
    }
  }
  return false;
}

@Component({
  selector: 'app-billing-document-links',
  imports: [TranslocoPipe, ButtonDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section
      class="grid gap-2 min-w-0 [overflow-wrap:anywhere]"
      data-testid="billing-documents"
      [attr.aria-label]="'billing.documents.heading' | transloco"
    >
      <h4 data-testid="billing-documents-heading">{{ 'billing.documents.heading' | transloco }}</h4>
      <p data-testid="billing-documents-purpose">{{ 'billing.documents.purpose' | transloco }}</p>
      <button
        pButton
        type="button"
        data-testid="billing-documents-list"
        [disabled]="busy()"
        [label]="(loaded() ? 'billing.documents.refresh' : 'billing.documents.view') | transloco"
        (click)="load()"
      ></button>
      @if (loaded() && rows().length === 0) {
        <p data-testid="billing-documents-empty">{{ 'billing.documents.empty' | transloco }}</p>
      }
      @for (doc of rows(); track doc.versionId) {
        <div
          class="grid gap-1 min-w-0"
          data-testid="billing-document-item"
          [attr.data-version]="doc.version"
          [attr.data-version-id]="doc.versionId"
        >
          <dl class="grid gap-1 min-w-0" data-testid="billing-document-metadata">
            <div class="min-w-0">
              <dt>{{ 'billing.documents.status' | transloco }}</dt>
              <dd class="m-0 min-w-0" data-testid="billing-document-status">
                {{
                  (doc.versionId === currentVersionId()
                    ? 'billing.documents.current'
                    : 'billing.documents.historical') | transloco
                }}
              </dd>
            </div>
            <div class="min-w-0">
              <dt>{{ 'billing.documents.issuer' | transloco }}</dt>
              <dd class="m-0 min-w-0" data-testid="billing-document-issuer">{{ doc.issuerName }}</dd>
            </div>
            <div class="min-w-0">
              <dt>{{ 'billing.documents.reference' | transloco }}</dt>
              <dd class="m-0 min-w-0" data-testid="billing-document-reference">{{ doc.issuerReference }}</dd>
            </div>
            <div class="min-w-0">
              <dt>{{ 'billing.documents.issuedOn' | transloco }}</dt>
              <dd class="m-0 min-w-0" data-testid="billing-document-issued-on">{{ doc.issuedOn }}</dd>
            </div>
            <div class="min-w-0">
              <dt>{{ 'billing.documents.version' | transloco }}</dt>
              <dd class="m-0 min-w-0" data-testid="billing-document-version">{{ doc.version }}</dd>
            </div>
            @if (doc.supersedesVersionId) {
              <div class="min-w-0">
                <dt>{{ 'billing.documents.supersedes' | transloco }}</dt>
                <dd class="m-0 min-w-0" data-testid="billing-document-supersedes">
                  <code class="break-all">{{ doc.supersedesVersionId }}</code>
                </dd>
              </div>
            }
            <div class="min-w-0">
              <dt>{{ 'billing.documents.hash' | transloco }}</dt>
              <dd class="m-0 min-w-0" data-testid="billing-document-hash"><code class="break-all">{{ doc.sha256 }}</code></dd>
            </div>
          </dl>
          <button
            pButton
            type="button"
            data-testid="billing-document-download"
            [disabled]="busy()"
            [label]="'billing.documents.download' | transloco"
            (click)="download(doc)"
          ></button>
        </div>
      }
      @if (nextBeforeVersion() !== null) {
        <button
          pButton
          type="button"
          severity="secondary"
          [outlined]="true"
          data-testid="billing-documents-older"
          [disabled]="busy()"
          [label]="'billing.documents.loadOlder' | transloco"
          (click)="loadOlder()"
        ></button>
      }
      @if (error(); as errorKey) {
        <p role="alert" data-testid="billing-documents-error">{{ errorKey | transloco }}</p>
      }
    </section>
  `,
})
export class BillingDocumentLinksComponent {
  readonly account = input.required<string>();
  readonly order = input.required<string>();

  private readonly context = inject(ShopContextService);
  private readonly api = inject(BillingDocumentService);
  private readonly blobs = inject(BlobDownloadService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly scope = computed(() => {
    const current = this.context.scope();
    return current ? { ...current, account: this.account(), order: this.order() } : null;
  });

  protected readonly rows = signal<readonly BillingDocument[]>([]);
  protected readonly currentVersionId = computed(() => this.rows()[0]?.versionId ?? null);
  protected readonly nextBeforeVersion = computed(() => {
    const list = this.rows();
    const oldest = list[list.length - 1];
    return oldest && oldest.version > 1 ? oldest.version : null;
  });
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private destroyed = false;
  private generation = 0;
  private appliedAuthorityRevision = 0;
  private appliedRecoveryRevision = 0;
  private accountDenialAlert = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      this.generation++;
    });
    effect(() => {
      const scope = this.scope();
      const state = scope ? untracked(() => this.authority.state(scope.userId, scope.account)) : null;
      this.appliedAuthorityRevision = state?.revision ?? 0;
      this.appliedRecoveryRevision = state?.recoveryRevision ?? 0;
      this.accountDenialAlert = !!state?.denied;
      this.clearState(state?.denied ? 'billing.denied' : null);
    });
    effect(() => {
      const scope = this.scope();
      if (!scope) return;
      const state = this.authority.state(scope.userId, scope.account);
      if (state.revision !== this.appliedAuthorityRevision) {
        this.appliedAuthorityRevision = state.revision;
        this.appliedRecoveryRevision = state.recoveryRevision;
        this.accountDenialAlert = state.denied;
        this.clearState(state.denied ? 'billing.denied' : null);
        return;
      }
      if (state.recoveryRevision !== this.appliedRecoveryRevision) {
        this.appliedRecoveryRevision = state.recoveryRevision;
        if (!state.denied && this.accountDenialAlert) {
          this.accountDenialAlert = false;
          this.error.set(null);
        }
      }
    });
  }

  protected load() {
    void this.run(async (scope, current) => {
      const documents = await this.api.list(scope, scope.order);
      if (!current()) return;
      this.confirmAuthority(scope);
      this.rows.set(documents);
      this.loaded.set(true);
    });
  }

  protected loadOlder() {
    const before = this.nextBeforeVersion();
    if (before === null) return;
    void this.run(async (scope, current) => {
      const older = await this.api.list(scope, scope.order, before);
      if (!current() || this.nextBeforeVersion() !== before) return;
      this.confirmAuthority(scope);
      if (older.length === 0) return;
      const existing = this.rows();
      const tail = existing[existing.length - 1];
      if (!tail || older[0].version >= tail.version) {
        this.error.set('billing.documents.error');
        return;
      }
      this.rows.set([...existing, ...older]);
    });
  }

  protected download(doc: BillingDocument) {
    void this.run(async (scope, current) => {
      const blob = await this.api.content(scope, scope.order, doc);
      if (!current()) return;
      this.confirmAuthority(scope);
      this.blobs.download(blob, billingDocumentFileName(doc.versionId));
    });
  }

  private async run(work: (scope: NonNullable<ReturnType<typeof this.scope>>, current: () => boolean) => Promise<void>) {
    const scope = this.scope();
    if (!scope || this.busy()) return;
    const generation = this.generation;
    const revision = this.authority.state(scope.userId, scope.account).revision;
    const current = () => !this.destroyed && this.scope() === scope && this.generation === generation
      && this.authority.state(scope.userId, scope.account).revision === revision;
    this.busy.set(true);
    this.error.set(null);
    this.accountDenialAlert = false;
    let ownDenial = false;
    try {
      await work(scope, current);
    } catch (failure) {
      ownDenial = await this.handleFailure(scope, current, failure);
    } finally {
      if ((current() || ownDenial) && !this.destroyed && this.scope() === scope) this.busy.set(false);
    }
  }

  private confirmAuthority(scope: NonNullable<ReturnType<typeof this.scope>>) {
    this.authority.confirm(scope.userId, scope.account);
    this.appliedRecoveryRevision = this.authority.state(scope.userId, scope.account).recoveryRevision;
  }

  private async handleFailure(
    scope: NonNullable<ReturnType<typeof this.scope>>,
    current: () => boolean,
    failure: unknown,
  ): Promise<boolean> {
    if (!current()) return false;
    const authLoss = failure instanceof HttpErrorResponse && (failure.status === 401 || failure.status === 403);
    const denied = await isAccountAccessDenied(failure);
    if (!current()) return false;
    if (denied || authLoss) {
      this.rows.set([]);
      this.loaded.set(false);
      this.error.set('billing.denied');
      if (denied) {
        this.accountDenialAlert = true;
        this.authority.deny(scope.userId, scope.account, new HttpErrorResponse({
          status: 403,
          error: { code: ACCOUNT_ACCESS_DENIED },
        }));
        const updated = this.authority.state(scope.userId, scope.account);
        this.appliedAuthorityRevision = updated.revision;
        this.appliedRecoveryRevision = updated.recoveryRevision;
        return true;
      }
      return false;
    }
    this.error.set('billing.documents.error');
    return false;
  }

  private clearState(error: string | null) {
    this.generation++;
    this.rows.set([]);
    this.loaded.set(false);
    this.busy.set(false);
    this.error.set(error);
  }
}
