import { type OnInit, ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideArrowRight, LucideFileText, LucidePencil, LucideStore } from '@lucide/angular';
import { type Observable, EMPTY, Subject, catchError, finalize, map, switchMap, takeWhile, tap, timer } from 'rxjs';

import { InputValidators, isValidGstin } from '../forms/input-validation';
import type { GstLookupReply, GstSetupChoice } from './gst-registration-lookup.models';

@Component({
  selector: 'app-gst-registration-start',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    IbButtonDirective,
    LucideArrowLeft,
    LucideArrowRight,
    LucideFileText,
    LucidePencil,
    LucideStore,
    ReactiveFormsModule,
    TranslocoPipe,
  ],
  templateUrl: './gst-registration-start.component.html',
  styleUrl: './gst-registration-start.component.scss',
})
export class GstRegistrationStartComponent implements OnInit {
  private readonly requests = new Subject<string | null>();

  readonly initialGstin = input('');
  readonly idPrefix = input('create-shop');
  readonly party = input(false);
  readonly lookupRegistration = input.required<(gstin: string) => Observable<GstLookupReply>>();
  readonly completed = output<GstSetupChoice>();
  readonly copy = computed(() => this.party() ? PARTY_GST_COPY : SHOP_GST_COPY);
  readonly canCancel = input(false);
  readonly blocked = input(false);
  readonly cancelled = output<void>();
  readonly hasGstin = new FormControl<'registered' | 'unregistered' | ''>('', { nonNullable: true });
  readonly gstin = new FormControl('', {
    nonNullable: true,
    validators: [...InputValidators.requiredText(), ...InputValidators.gstin()],
  });
  readonly showingLookup = signal(false);
  readonly loading = signal(false);
  readonly lookupError = signal('');
  readonly retryAfter = signal<number | null>(null);
  readonly announcedRetryAfter = signal<number | null>(null);

  readonly lookupInputId = computed(() => `${this.idPrefix()}-lookup-gstin`);
  readonly lookupErrorId = computed(() => `${this.idPrefix()}-lookup-error`);
  readonly titleId = computed(() => `${this.idPrefix()}-gst-title`);
  readonly lookupDescribedBy = computed(() => (this.lookupError() ? this.lookupErrorId() : null));
  readonly findDisabled = computed(() => this.loading() || this.retryAfter() !== null || this.blocked());
  readonly findLabelKey = computed(() => (this.loading() ? this.copy().finding : this.copy().find));

  constructor() {
    this.gstin.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.cancelLookup());
    this.requests.pipe(
      switchMap((gstin) => gstin ? this.lookup(gstin) : EMPTY),
      takeUntilDestroyed(),
    ).subscribe();
  }

  ngOnInit(): void {
    if (this.initialGstin()) {
      this.hasGstin.setValue('registered');
      this.gstin.setValue(this.initialGstin());
      this.showingLookup.set(true);
    }
  }

  onLookupSubmit(event: Event): void {
    event.preventDefault();
    this.find();
  }

  onChoiceSubmit(event: Event): void {
    event.preventDefault();
    this.continue();
  }

  continue(): void {
    if (this.blocked()) {
      return;
    }

    const choice = this.hasGstin.value;
    if (choice === 'registered') {
      this.showingLookup.set(true);
    } else if (choice === 'unregistered') {
      this.completed.emit({ kind: 'unregistered' });
    }
  }

  previous(): void {
    this.cancelLookup();
    this.showingLookup.set(false);
  }

  manual(): void {
    if (this.blocked()) {
      return;
    }

    this.cancelLookup();
    this.completed.emit({ kind: 'manual' });
  }

  find(): void {
    if (this.findDisabled()) {
      return;
    }

    const gstin = this.gstin.value.trim().toUpperCase();
    if (!isValidGstin(gstin)) {
      this.gstin.markAsTouched();
      this.lookupError.set('shops.createGst.invalid');
      return;
    }

    this.lookupError.set('');
    this.requests.next(gstin);
  }

  private lookup(gstin: string) {
    this.loading.set(true);
    return this.lookupRegistration()(gstin).pipe(
      switchMap((reply) => this.applyReply(reply, gstin)),
      catchError((error: { error?: unknown; status?: number }) => {
        this.lookupError.set(lookupErrorKey(error));
        return EMPTY;
      }),
      finalize(() => this.loading.set(false)),
    );
  }

  private applyReply(reply: GstLookupReply, gstin: string) {
    this.loading.set(false);
    if ('retryAfterSeconds' in reply) {
      return this.startRetryCountdown(reply.retryAfterSeconds);
    }

    if (reply.gstin !== gstin) {
      this.lookupError.set('shops.createGst.unavailable');
      return EMPTY;
    }

    this.completed.emit({ kind: 'lookup', registration: reply });
    return EMPTY;
  }

  private startRetryCountdown(seconds: number) {
    const retryAt = Date.now() + seconds * 1_000;
    const delay = seconds > 0 ? seconds : null;
    this.retryAfter.set(delay);
    this.announcedRetryAfter.set(delay);
    return timer(1_000, 1_000).pipe(
      // A background tab can delay ticks, so calculate remaining time from the deadline.
      map(() => Math.ceil((retryAt - Date.now()) / 1_000)),
      takeWhile((remaining) => remaining > 0),
      tap((remaining) => this.retryAfter.set(remaining)),
      finalize(() => {
        this.retryAfter.set(null);
        this.announcedRetryAfter.set(null);
      }),
    );
  }

  private cancelLookup(): void {
    this.requests.next(null);
    this.lookupError.set('');
  }
}

function lookupErrorKey(error: { error?: unknown; status?: number }): string {
  switch (problemCode(error.error)) {
    case 'Shop.GstLookupInvalidGstin':
      return 'shops.createGst.invalid';
    case 'Shop.GstLookupNotFound':
      return 'shops.createGst.notFound';
    case 'Supplier.UserIsNotOwner':
      return 'errors.suppliers.onlyOwnerCanManageSuppliers';
    case 'Shop.MembershipNotFound':
      return 'errors.shops.membershipNotFound';
    case 'Auth.SessionInvalidated':
      return 'errors.auth.sessionVerificationFailed';
    default:
      if (error.status === 429) {
        return 'shops.createGst.throttled';
      }
      if (error.status === 401) {
        return 'errors.auth.sessionVerificationFailed';
      }
      if (error.status === 403) {
        return 'shops.createGst.forbidden';
      }
      return 'shops.createGst.unavailable';
  }
}

const SHOP_GST_COPY = {
  title: 'shops.createGst.title',
  hint: 'shops.createGst.hint',
  registered: 'shops.createGst.registered',
  registeredHint: 'shops.createGst.registeredHint',
  unregistered: 'shops.createGst.unregistered',
  unregisteredHint: 'shops.createGst.unregisteredHint',
  lookupTitle: 'shops.createGst.lookupTitle',
  lookupHint: 'shops.createGst.lookupHint',
  find: 'shops.createGst.find',
  finding: 'shops.createGst.finding',
};

const PARTY_GST_COPY = {
  title: 'parties.createGst.title',
  hint: 'parties.createGst.hint',
  registered: 'parties.createGst.registered',
  registeredHint: 'parties.createGst.registeredHint',
  unregistered: 'parties.createGst.unregistered',
  unregisteredHint: 'parties.createGst.unregisteredHint',
  lookupTitle: 'parties.createGst.lookupTitle',
  lookupHint: 'parties.createGst.lookupHint',
  find: 'parties.createGst.find',
  finding: 'parties.createGst.finding',
};
