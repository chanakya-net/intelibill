import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, type ParamMap, RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { injectAdminLanguage, injectAdminTranslations } from '../../core/i18n/admin-languages';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../core/ui/workspace-tabs.component';
import { formatIstExact, statusReaders } from '../accounts/account-status-api.service';
import { exactIstInstant } from '../accounts/trial-extension-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import { buildRestrictionsTabs, SUSPENSION_PROPAGATION_LABELS, suspensionErrorKey } from './restrictions-tabs';
import {
  SuspensionApi, SuspensionRefusal, type ReleaseImpact, type SuspensionCommand,
  type SuspensionImpact, type SuspensionSelection, type SuspensionStatus,
} from './suspension-api.service';
import { SuspensionDrafts, type PendingSuspension } from './suspension-drafts';

const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

@Component({
  selector: 'adm-suspension-page',
  imports: [
    WorkspaceHeaderComponent, WorkspaceTabsComponent, AdminRecordPickerComponent,
    ReactiveFormsModule, RouterLink, IbButtonDirective, LucideRefreshCw, TranslocoPipe,
  ],
  templateUrl: './suspension-page.component.html',
  styleUrls: ['../form-page.css', './suspension-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SuspensionPageComponent {
  private readonly admin = inject(AdminSessionService);
  private readonly api = inject(SuspensionApi);
  private readonly drafts = inject(SuspensionDrafts);
  private readonly destroy = inject(DestroyRef);
  private readonly transloco = inject(TranslocoService);
  private readonly linked = toSignal(inject(ActivatedRoute).queryParamMap);

  protected readonly canSuspend = computed(() => this.admin.capabilities().includes('security-administrator'));
  protected readonly canRead = computed(() => this.canSuspend() || this.admin.capabilities().includes('support'));
  protected readonly canReadReopening = computed(() =>
    statusReaders.some((capability) => this.admin.capabilities().includes(capability)),
  );
  protected readonly impact = signal<SuspensionImpact | null>(null);
  protected readonly releaseImpact = signal<ReleaseImpact | null>(null);
  protected readonly releaseReason = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.maxLength(1000)],
  });
  protected readonly saved = signal<readonly SuspensionStatus[]>([]);
  protected readonly pending = signal<PendingSuspension | null>(null);
  protected readonly busy = signal(false);
  protected readonly language = injectAdminLanguage();
  protected readonly error = signal<string | null>(null);
  protected readonly activeAccount = signal('');
  protected readonly format = (value: string | null) => formatIstExact(value, this.language());
  protected readonly labels = SUSPENSION_PROPAGATION_LABELS;
  protected readonly form = inject(FormBuilder).nonNullable.group({
    accountId: ['', [Validators.required, Validators.pattern(uuid)]],
    scope: [''], shopId: [''], mode: [''], effectiveAt: [''],
    customerExplanation: ['', [Validators.required, Validators.maxLength(500)]],
    internalReason: ['', [Validators.required, Validators.maxLength(1000)]],
    reviewReference: ['', [Validators.required, Validators.maxLength(120)]],
  });

  protected readonly validAccount = computed(() => {
    const id = this.activeAccount().trim().toLowerCase();
    return uuid.test(id) ? id : null;
  });
  protected readonly backQueryParams = computed(() => (this.validAccount() ? { account: this.validAccount() } : null));
  protected readonly devicePermitsQuery = computed(() => (this.validAccount() ? { account: this.validAccount(), tab: 'devices' } : null));
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly subTabs = computed(() => {
    this.tabTranslations();
    const opts = { includeSuspensions: true, includeReopening: this.canReadReopening() };
    return buildRestrictionsTabs(this.transloco, this.validAccount(), opts);
  });

  private generation = 0;
  private requestGeneration = 0;

  constructor() {
    effect(() => {
      this.admin.sessionId();
      this.admin.adminId();
      const linked = this.linked();
      this.form.reset();
      this.activeAccount.set('');
      this.clearResults();
      untracked(() => this.preselect(linked));
    });
    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => this.error.set(null));
    const controls = this.form.controls;
    for (const control of [controls.accountId, controls.scope, controls.shopId]) {
      control.valueChanges.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => this.impact.set(null));
    }
    controls.accountId.valueChanges.pipe(takeUntilDestroyed(this.destroy)).subscribe((value) => {
      this.activeAccount.set(value);
      controls.shopId.setValue('');
      this.form.patchValue({ shopId: '', customerExplanation: '', internalReason: '', reviewReference: '' });
      this.clearResults();
    });
  }

  /** A validated linked account fills the form and auto-loads saved restrictions without previewing or saving. */
  private preselect(linked: ParamMap | undefined): void {
    const account = linked?.get('account') ?? '';
    const shop = linked?.get('shop') ?? '';
    if (!uuid.test(account) || (linked?.has('shop') && !uuid.test(shop))) return;
    const normalized = account.toLowerCase();
    this.form.controls.accountId.setValue(normalized);
    this.activeAccount.set(normalized);
    if (this.canSuspend()) this.form.patchValue(uuid.test(shop) ? { scope: 'Shop', shopId: shop.toLowerCase() } : { scope: 'Account' });
    if (this.canRead()) this.refresh();
  }

  protected preview(): void {
    const value = this.form.getRawValue();
    const selection: SuspensionSelection | null = value.scope === 'Account' ? { scope: 'Account', shopId: null }
      : value.scope === 'Shop' && uuid.test(value.shopId) ? { scope: 'Shop', shopId: value.shopId.toLowerCase() } : null;
    if (!selection) {
      this.error.set('resolution.restrictions.errors.scopeRequired');
      return;
    }
    void this.run(async (account, admin, session) => {
      const pending = await this.drafts.read(admin, account);
      if (!this.current(account, admin, session)) return;
      this.pending.set(pending);
      if (pending) return;
      const impact = await firstValueFrom(this.api.preview(account, selection, session));
      if (this.current(account, admin, session) && this.form.controls.scope.value === selection.scope
        && (selection.scope === 'Account' || this.form.controls.shopId.value.toLowerCase() === selection.shopId)) {
        this.clearRelease();
        this.impact.set(impact);
      }
    });
  }

  protected suspend(): void {
    const impact = this.impact();
    if (!impact || impact.alreadySuspended || !this.canSuspend()) return;
    const value = this.form.getRawValue();
    const effectiveAt = value.effectiveAt.trim() ? exactIstInstant(value.effectiveAt) : null;
    const customerExplanation = value.customerExplanation.trim();
    const internalReason = value.internalReason.trim();
    const reviewReference = value.reviewReference.trim();
    if (this.form.invalid || !customerExplanation || !internalReason || !reviewReference
      || (value.mode !== 'Security' && value.mode !== 'Trading') || (value.effectiveAt.trim() && !effectiveAt)) {
      this.error.set('resolution.restrictions.errors.formIncomplete');
      return;
    }
    const command: SuspensionCommand = {
      scope: impact.selection.scope, shopId: impact.selection.shopId, operationKey: crypto.randomUUID(),
      mode: value.mode, effectiveAt, customerExplanation, internalReason, reviewReference,
      expectedVersion: impact.version, impactDigest: impact.impactDigest,
    };
    void this.run((account, admin, session) => this.claimAndSend({ adminId: admin, accountId: account, command }, session));
  }

  protected previewRelease(restriction: SuspensionStatus): void {
    if (!this.canSuspend() || restriction.release || this.busy()) return;
    this.clearRelease();
    this.impact.set(null);
    void this.run(async (account, admin, session) => {
      const pending = await this.drafts.read(admin, account);
      if (!this.current(account, admin, session)) return;
      this.pending.set(pending);
      if (pending) return;
      const impact = await firstValueFrom(this.api.previewRelease(account, restriction.id, session));
      if (this.current(account, admin, session) && impact.restrictionId === restriction.id) {
        this.releaseImpact.set(impact);
      }
    });
  }

  protected confirmRelease(): void {
    const impact = this.releaseImpact();
    const reason = this.releaseReason.value.trim();
    if (!impact || !reason || this.releaseReason.invalid || !this.canSuspend() || this.pending()) return;
    const command = {
      reason, expectedVersion: impact.version, impactDigest: impact.impactDigest, operationKey: crypto.randomUUID(),
    };
    void this.run((account, admin, session) => this.claimAndSend({
      adminId: admin, accountId: account, restrictionId: impact.restrictionId, command,
    }, session));
  }

  protected retry(): void {
    const pending = this.pending();
    if (pending && this.canSuspend()) void this.run(async (_, __, session) => this.send(pending, session));
  }

  protected refresh(): void {
    void this.run(async (account, admin, session) => {
      const pending = this.canSuspend() ? await this.drafts.read(admin, account) : null;
      const saved = await firstValueFrom(this.api.list(account, session));
      if (this.current(account, admin, session)) {
        this.saved.set(saved);
        this.pending.set(pending);
      }
    });
  }

  protected propagationLabel(code: keyof typeof this.labels): string {
    this.language();
    const key = `resolution.restrictions.propagation.${code}`;
    const value = this.transloco.translate(key);
    return value === key ? this.labels[code] : value;
  }

  private async claimAndSend(draft: PendingSuspension, session: string): Promise<void> {
    const pending = await this.drafts.claim(draft);
    if (!this.current(draft.accountId, draft.adminId, session)) return;
    this.pending.set(pending);
    if (pending.command.operationKey === draft.command.operationKey) await this.send(pending, session);
  }

  private async send(pending: PendingSuspension, session: string): Promise<void> {
    const { accountId, adminId } = pending;
    try {
      const operation = pending.restrictionId !== undefined
        ? this.api.release(accountId, pending.restrictionId, pending.command, session)
        : this.api.suspend(accountId, pending.command, session);
      const saved = await firstValueFrom(operation);
      await this.drafts.clear(pending);
      if (this.current(accountId, adminId, session)) {
        this.pending.set(null);
        this.impact.set(null);
        this.clearRelease();
        this.saved.update((items) => [saved, ...items.filter((item) => item.id !== saved.id)]);
        this.form.patchValue({ customerExplanation: '', internalReason: '', reviewReference: '' });
      }
    } catch (error) {
      if (error instanceof SuspensionRefusal) {
        await this.drafts.clear(pending);
        if (this.current(accountId, adminId, session)) {
          this.pending.set(null);
          this.impact.set(null);
          this.clearRelease();
        }
      }
      throw error;
    }
  }

  private async run(work: (account: string, admin: string, session: string) => Promise<void>): Promise<void> {
    const account = this.form.controls.accountId.value.toLowerCase();
    const admin = this.admin.adminId();
    const session = this.admin.sessionId();
    if (this.busy() || !this.canRead() || !admin || !session) return;
    if (!uuid.test(account)) {
      this.error.set('resolution.restrictions.errors.accountInvalid');
      return;
    }
    this.error.set(null);
    this.requestGeneration = this.generation;
    this.busy.set(true);
    try {
      await work(account, admin, session);
    } catch (error) {
      if (this.current(account, admin, session)) this.error.set(this.errorText(error));
    } finally {
      this.busy.set(false);
    }
  }

  private current(account: string, admin: string, session: string): boolean {
    return !this.destroy.destroyed && this.requestGeneration === this.generation
      && this.form.controls.accountId.value.toLowerCase() === account
      && this.admin.adminId() === admin && this.admin.sessionId() === session;
  }

  private clearRelease(): void {
    this.releaseImpact.set(null);
    this.releaseReason.reset();
  }

  private clearResults(): void {
    this.generation++;
    this.clearRelease();
    this.impact.set(null);
    this.saved.set([]);
    this.pending.set(null);
    this.error.set(null);
  }

  private errorText(error: unknown): string {
    const response = error instanceof SuspensionRefusal ? error.response : error;
    const code = response instanceof HttpErrorResponse ? response.error?.code : null;
    return suspensionErrorKey(code, !!this.pending());
  }
}
