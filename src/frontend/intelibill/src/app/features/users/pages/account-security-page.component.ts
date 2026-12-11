import { DatePipe } from '@angular/common';
import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  IbButtonDirective,
  IbCardComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideEye, LucideEyeOff, LucideLogOut, LucideMonitor, LucideRefreshCw, LucideShieldCheck } from '@lucide/angular';
import { Store } from '@ngrx/store';
import { finalize, switchMap } from 'rxjs';

import type { DeviceSession, SignInMethods } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { identityError, identityFailureMessage } from '../../../core/auth/identity-errors';
import { type IdentityOperation, type IdentityOutcome, IdentityFlowService } from '../../../core/auth/identity-flow.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import type { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { SessionService } from '../services/session.service';
import { UsersActions } from '../state/users.actions';
import {
  selectUsersErrorMessage,
  selectUsersLastMutationSucceeded,
  selectUsersLastMutationType,
  selectUsersSubmitting,
} from '../state/users.selectors';

/**
 * The whole account on one page: the personal details the person edits themselves, the verified
 * email and sign-in methods behind a fresh password check, and the devices holding a session.
 */
@Component({
  selector: 'app-account-security-page',
  standalone: true,
  imports: [
    DatePipe,
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    IbCardComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideEye,
    LucideEyeOff,
    LucideLogOut,
    LucideMonitor,
    LucideRefreshCw,
    LucideShieldCheck,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './account-security-page.component.html',
  styleUrl: './account-security-page.component.scss',
})
export class AccountSecurityPageComponent implements OnInit {
  readonly auth = inject(AuthService);
  private readonly flow = inject(IdentityFlowService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly sessions = inject(SessionService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly localizationService = inject(LocalizationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly emptyDevicesIcon = LucideMonitor.icon;
  readonly methods = signal<SignInMethods | null>(null);
  readonly devices = signal<readonly DeviceSession[]>([]);
  readonly devicesBusy = signal(false);
  readonly confirmingEndAll = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly operation = signal<IdentityOperation | null>(null);
  readonly showReauthPassword = signal(false);
  readonly profileSubmitting = this.store.selectSignal(selectUsersSubmitting);
  readonly profileError = this.store.selectSignal(selectUsersErrorMessage);
  readonly profileNotice = signal('');
  private readonly lastMutationType = this.store.selectSignal(selectUsersLastMutationType);
  private readonly lastMutationSucceeded = this.store.selectSignal(selectUsersLastMutationSucceeded);
  private readonly profileSavePending = signal(false);

  readonly profileForm = this.formBuilder.nonNullable.group({
    firstName: ['', InputValidators.requiredText(100)],
    lastName: ['', InputValidators.requiredText(100)],
    email: ['', InputValidators.email({ required: false })],
    phoneNumber: ['', InputValidators.phoneNumber({ required: false, maxLength: 32 })],
  });
  readonly passwordForm = this.formBuilder.nonNullable.group({
    password: ['', InputValidators.requiredText()],
  });
  private readonly typedEmail = toSignal(this.profileForm.controls.email.valueChanges, {
    initialValue: this.profileForm.controls.email.value,
  });

  readonly emailChangeRequested = computed(() => {
    const typed = this.typedEmail().trim();
    const current = this.auth.session()?.user?.email ?? '';
    return typed.length > 0 && typed.toLowerCase() !== current.toLowerCase();
  });

  constructor() {
    this.profileForm.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    this.passwordForm.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    effect(() => {
      const saved = this.lastMutationType() === 'update-profile' && this.lastMutationSucceeded();
      if (!this.profileSavePending() || !saved || this.profileSubmitting()) {
        return;
      }
      this.profileSavePending.set(false);
      this.store.dispatch(UsersActions.clearMutationStatus());
      this.profileNotice.set('profile.profileSaved');
    });
  }

  ngOnInit(): void {
    if (this.route.snapshot.queryParamMap.get('identity') === 'pending') {
      this.notice.set('identity.emailPending');
    }
    const failureMessage = identityFailureMessage(this.route.snapshot.queryParamMap.get('identity'));
    if (failureMessage) {
      this.error.set(failureMessage);
    }
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
    this.fillProfileForm();
    this.loadMethods();
    this.loadDevices();
  }

  toggleReauthPassword(): void {
    this.showReauthPassword.update((visible) => !visible);
  }

  saveProfile(): void {
    if (this.profileSubmitting()) {
      return;
    }
    if (this.profileForm.invalid) {
      this.profileForm.markAllAsTouched();
      return;
    }
    const user = this.auth.session()?.user;
    if (!user) {
      return;
    }
    const payload = {
      firstName: this.profileForm.controls.firstName.value.trim(),
      lastName: this.profileForm.controls.lastName.value.trim(),
      email: user.email ?? '',
      phoneNumber: this.toNullable(this.profileForm.controls.phoneNumber.value),
      language: user.language ?? this.localizationService.currentLanguage(),
    };
    this.profileNotice.set('');
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
    this.profileSavePending.set(true);
    this.store.dispatch(UsersActions.updateProfileRequested({ payload }));
    if (this.emailChangeRequested()) {
      this.choose({ kind: 'email', email: this.profileForm.controls.email.value.trim() });
    }
  }

  loadDevices(): void {
    this.devicesBusy.set(true);
    this.sessions
      .getMySessions()
      .pipe(
        finalize(() => this.devicesBusy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (devices) => this.devices.set(devices),
        error: (error) => this.error.set(identityError(error)),
      });
  }

  endDevice(device: DeviceSession): void {
    if (this.devicesBusy()) {
      return;
    }
    this.devicesBusy.set(true);
    this.error.set('');
    this.sessions
      .revokeSession(device.sessionId)
      .pipe(
        finalize(() => this.devicesBusy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => (device.isCurrent ? this.signOutHere() : this.loadDevices()),
        error: (error) => this.error.set(identityError(error)),
      });
  }

  askEndAllDevices(): void {
    if (!this.devicesBusy()) {
      this.confirmingEndAll.set(true);
    }
  }

  cancelEndAllDevices(): void {
    if (!this.devicesBusy()) {
      this.confirmingEndAll.set(false);
    }
  }

  endAllDevices(): void {
    if (this.devicesBusy()) {
      return;
    }
    this.confirmingEndAll.set(false);
    this.devicesBusy.set(true);
    this.error.set('');
    this.sessions
      .revokeAllSessions()
      .pipe(
        finalize(() => this.devicesBusy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => this.signOutHere(),
        error: (error) => this.error.set(identityError(error)),
      });
  }

  loadMethods(): void {
    this.busy.set(true);
    this.auth
      .getSignInMethods()
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (methods) => this.methods.set(methods),
        error: (error) => this.error.set(identityError(error)),
      });
  }

  cancel(): void {
    if (!this.busy()) {
      this.operation.set(null);
      this.passwordForm.reset();
    }
  }

  confirmPassword(): void {
    const operation = this.operation();
    if (!operation || this.busy()) {
      return;
    }
    if (this.passwordForm.invalid) {
      this.passwordForm.markAllAsTouched();
      return;
    }
    this.busy.set(true);
    this.error.set('');
    const password = this.passwordForm.controls.password.value;
    this.passwordForm.reset();
    this.auth
      .reauthenticate(password)
      .pipe(
        switchMap((proof) => this.flow.perform(operation, proof)),
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => this.finish(result),
        error: (error) => this.fail(error),
      });
  }

  private fillProfileForm(): void {
    const user = this.auth.session()?.user;
    if (!user) {
      return;
    }
    this.profileForm.patchValue({
      firstName: user.firstName,
      lastName: user.lastName,
      email: user.email ?? '',
      phoneNumber: user.phoneNumber ?? '',
    });
  }

  private toNullable(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  private signOutHere(): void {
    this.auth.clearSession();
    void this.router.navigateByUrl('/login');
  }

  private choose(operation: IdentityOperation): void {
    if (this.busy()) {
      return;
    }
    this.error.set('');
    this.notice.set('');
    this.passwordForm.reset();
    this.operation.set(operation);
  }

  private finish(result: IdentityOutcome): void {
    if (result === 'email-pending') {
      this.notice.set('identity.emailPending');
      this.operation.set(null);
      this.profileForm.controls.email.setValue(this.auth.session()?.user?.email ?? '');
    }
  }

  private fail(error: Parameters<typeof identityError>[0]): void {
    this.error.set(identityError(error));
    this.operation.set(null);
    this.passwordForm.reset();
  }
}
