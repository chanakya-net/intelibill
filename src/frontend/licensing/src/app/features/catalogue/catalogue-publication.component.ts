import { Location } from '@angular/common';
import type { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { type Observable, finalize } from 'rxjs';
import { CatalogueApi, type PlanItem, type TrialDraft } from './catalogue-api.service';
import type { PreparedPublication, PublicationPreparation, PublicationTarget } from './catalogue-publication.models';
import { CatalogueSnapshotComponent } from './catalogue-snapshot.component';

const confirmMfaErrorKeys: Record<string, string> = {
  'Mfa.InvalidProof': 'catalogue.publication.errors.mfaInvalidProof',
  'Mfa.Throttled': 'catalogue.publication.errors.mfaThrottled',
  'Mfa.KeyUnavailable': 'catalogue.publication.errors.mfaKeyUnavailable',
};

@Component({
  selector: 'adm-catalogue-publication',
  imports: [IbButtonDirective, RouterLink, TranslocoPipe, CatalogueSnapshotComponent],
  templateUrl: './catalogue-publication.component.html',
  styleUrls: ['../form-page.css', './catalogue-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CataloguePublicationComponent {
  private readonly api = inject(CatalogueApi);
  private readonly destroy = inject(DestroyRef);
  private readonly location = inject(Location);
  private readonly route = inject(ActivatedRoute);

  readonly plan = input<PlanItem | null>(null);
  readonly trial = input<TrialDraft | null>(null);
  readonly currentTrialVersionId = input<string | null>(null);
  readonly published = output<PreparedPublication>();
  readonly denied = output<void>();

  protected readonly busy = signal(false);
  protected readonly key = signal<string | null>(this.route.snapshot.queryParamMap.get('publication'));
  protected readonly operation = signal<PreparedPublication | null>(null);
  protected readonly error = signal('');
  protected readonly acknowledged = signal(false);
  protected readonly otp = signal('');
  protected readonly mfaNeeded = signal(false);
  protected readonly stale = signal(false);
  protected readonly outcomeUnconfirmed = signal(false);
  protected readonly target = signal<PublicationTarget | null>(null);

  protected readonly trialReady = computed(() => this.trial()?.complete === true);
  protected readonly planReady = computed(
    () => this.plan()?.draft.complete === true && !!this.currentTrialVersionId(),
  );
  protected readonly planNeedsTrial = computed(
    () => this.plan()?.draft.complete === true && !this.currentTrialVersionId(),
  );
  protected readonly inputsDisabled = computed(() => this.busy() || this.stale() || this.mfaNeeded());
  protected readonly canConfirm = computed(
    () => this.acknowledged() && this.otp().length === 6 && !this.inputsDisabled(),
  );
  protected readonly canClosePreview = computed(() => !this.outcomeUnconfirmed() || this.stale());
  protected readonly signInQueryParams = computed(() => {
    const key = this.key();
    return key ? { returnTo: `/catalogue?publication=${key}` } : null;
  });

  constructor() {
    if (this.key()) {
      this.recover();
    }
  }

  protected choosePlan() {
    const item = this.plan();
    if (!item?.draft.complete || !this.currentTrialVersionId() || this.key()) {
      return;
    }
    this.target.set({ planId: item.planId, versionId: item.draft.versionId, expectedVersion: item.draft.version });
  }

  protected chooseTrial() {
    const trial = this.trial();
    if (!trial?.complete || this.key()) {
      return;
    }
    this.target.set({ planId: null, versionId: trial.versionId, expectedVersion: trial.version });
  }

  protected toggleAcknowledgement(event: Event) {
    this.acknowledged.set((event.target as HTMLInputElement).checked);
  }

  protected updateOtp(event: Event) {
    const input = event.target as HTMLInputElement;
    const digits = input.value.replace(/\D/g, '').slice(0, 6);
    if (input.value !== digits) {
      input.value = digits;
    }
    this.otp.set(digits);
  }

  protected prepare(event: SubmitEvent, form: HTMLFormElement) {
    event.preventDefault();
    const target = this.target();
    const reason = String(new FormData(form).get('publicationReason') ?? '').trim();
    if (!target || !reason || this.busy() || this.key()) {
      return;
    }
    const key = crypto.randomUUID();
    const preparation: PublicationPreparation = {
      operationKey: key,
      reason,
      trialPolicyVersionId: target.planId ? this.currentTrialVersionId() : null,
    };
    this.storeKey(key);
    this.run(this.api.preparePublication(target, preparation), 'prepare');
  }

  protected confirm(event: SubmitEvent, otpInput: HTMLInputElement) {
    event.preventDefault();
    const prepared = this.operation();
    const code = this.otp();
    if (!prepared || prepared.publishedAt || !this.canConfirm()) {
      return;
    }
    this.otp.set('');
    otpInput.value = '';
    this.run(this.api.confirmPublication(prepared, code), 'confirm');
  }

  protected recover() {
    const key = this.key();
    if (key && !this.busy()) {
      this.run(this.api.recoverPublication(key), 'recover');
    }
  }

  protected close() {
    this.storeKey(null);
    this.operation.set(null);
    this.target.set(null);
    this.error.set('');
    this.acknowledged.set(false);
    this.otp.set('');
    this.mfaNeeded.set(false);
    this.stale.set(false);
    this.outcomeUnconfirmed.set(false);
  }

  private run(request: Observable<PreparedPublication>, action: 'prepare' | 'confirm' | 'recover') {
    this.busy.set(true);
    this.error.set('');
    this.mfaNeeded.set(false);
    this.outcomeUnconfirmed.set(false);
    request.pipe(
      takeUntilDestroyed(this.destroy),
      finalize(() => this.busy.set(false)),
    ).subscribe({
      next: (operation) => {
        this.operation.set(operation);
        this.target.set(null);
        this.stale.set(false);
        this.acknowledged.set(false);
        this.otp.set('');
        if (operation.publishedAt && action !== 'prepare') {
          this.published.emit(operation);
        }
      },
      error: (error: HttpErrorResponse) => this.refuse(error, action),
    });
  }

  private refuse(error: HttpErrorResponse, action: 'prepare' | 'confirm' | 'recover') {
    const code = problemCode(error.error);
    if (action === 'confirm' && code && code in confirmMfaErrorKeys) {
      this.error.set(confirmMfaErrorKeys[code]);
      return;
    }
    if (code === 'Mfa.Unavailable') {
      this.mfaNeeded.set(true);
      this.acknowledged.set(false);
      this.error.set('catalogue.publication.errors.mfaUnavailable');
      return;
    }
    if (code === 'Catalogue.RecentMfaRequired') {
      if (action === 'prepare') {
        this.storeKey(null);
      }
      this.mfaNeeded.set(true);
      this.acknowledged.set(false);
      this.error.set('catalogue.publication.errors.recentMfa');
      return;
    }
    if (code === 'Catalogue.PublicationNotApproved') {
      if (action === 'prepare') {
        this.storeKey(null);
      }
      this.acknowledged.set(false);
      this.error.set('catalogue.publication.errors.notApproved');
      return;
    }
    if (error.status === 401 || error.status === 403) {
      this.operation.set(null);
      this.target.set(null);
      this.acknowledged.set(false);
      this.error.set('catalogue.publication.errors.accessDenied');
      this.denied.emit();
      return;
    }
    if (error.status === 409 && action === 'confirm') {
      this.stale.set(true);
      this.acknowledged.set(false);
      this.error.set('catalogue.publication.errors.conflict');
      return;
    }
    if (action === 'prepare' && [400, 403, 409].includes(error.status)) {
      this.storeKey(null);
      this.error.set('catalogue.publication.errors.prepareFailed');
      return;
    }
    this.acknowledged.set(false);
    this.outcomeUnconfirmed.set(true);
    this.error.set('catalogue.publication.errors.unconfirmed');
  }

  private storeKey(key: string | null) {
    const url = new URL(this.location.path() || '/catalogue', 'https://catalogue.invalid');
    if (key) {
      url.searchParams.set('publication', key);
    } else {
      url.searchParams.delete('publication');
    }
    this.location.replaceState(url.pathname + url.search);
    this.key.set(key);
  }
}
