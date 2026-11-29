import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective, IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideEye, LucideEyeOff, LucideGlobe } from '@lucide/angular';
import { Store } from '@ngrx/store';

import { ApiErrorPayload } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { identityFailureMessage } from '../../../core/auth/identity-errors';
import { IdentityFlowService } from '../../../core/auth/identity-flow.service';
import { NATIVE_LANGUAGE_NAMES, SupportedLanguage } from '../../../core/i18n/language.constants';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { AuthKitStylesComponent } from '../../../shared/styles/ui-kit/auth-kit-styles.component';

@Component({
  selector: 'app-login-page',
  standalone: true,
  imports: [
    AuthKitStylesComponent,
    ReactiveFormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbThemeToggleComponent,
    LucideEye,
    LucideEyeOff,
    LucideGlobe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './login-page.component.html',
  styleUrl: './login-page.component.scss',
})
export class LoginPageComponent implements OnInit {
  private readonly authService = inject(AuthService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly store = inject(Store<RootState>);
  private readonly localizationService = inject(LocalizationService);
  private readonly identityFlow = inject(IdentityFlowService);
  private readonly destroyRef = inject(DestroyRef);

  /** Hidden until the server says phone sign-in exists here, so nobody is led into a refusal. */
  readonly phoneAuthEnabled = signal(false);
  readonly showPassword = signal(false);
  readonly serverError = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);
  readonly isHttpLoading = this.store.selectSignal((state) => state.httpUi.pendingRequests > 0);
  readonly supportedLanguages = this.localizationService.supportedLanguages;
  readonly currentLanguage = this.localizationService.currentLanguage;
  readonly nativeLanguageNames = NATIVE_LANGUAGE_NAMES;

  readonly form = this.formBuilder.nonNullable.group({
    identifier: ['', InputValidators.requiredText()],
    password: ['', InputValidators.requiredText()],
    rememberMe: [true],
  });

  ngOnInit(): void {
    if (this.authService.isAuthenticated()) {
      void this.router.navigateByUrl(this.identityFlow.afterSignIn());
      return;
    }

    const rememberedIdentifier = this.authService.getLastRememberedIdentifier();
    if (rememberedIdentifier) {
      this.form.controls.identifier.setValue(rememberedIdentifier);
      this.form.controls.rememberMe.setValue(true);
    }

    this.authService
      .getPhoneAuthAvailability()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (availability) => this.phoneAuthEnabled.set(availability.enabled),
        error: () => this.phoneAuthEnabled.set(false),
      });

    const identityStatus = this.route.snapshot.queryParamMap.get('identity');
    if (identityStatus === 'updated') {
      this.successMessage.set('identity.signInAgain');
    }
    const failureMessage = identityFailureMessage(identityStatus);
    if (failureMessage) {
      this.serverError.set(failureMessage);
    }
    if (this.identityFlow.pendingVerification()) {
      this.successMessage.set('identity.originalAccountRequired');
    }
    const passwordResetSuccess =
      this.route.snapshot.queryParamMap.get('passwordReset') === 'success' ||
      !!this.router.getCurrentNavigation()?.extras.state?.['passwordResetSuccess'];
    if (passwordResetSuccess) {
      this.successMessage.set('auth.resetPassword.successMessage');
    }
  }

  togglePasswordVisibility(): void {
    this.showPassword.update((visible) => !visible);
  }

  onSubmit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.serverError.set(null);
    this.successMessage.set(null);

    const { identifier, password, rememberMe } = this.form.getRawValue();

    this.authService
      .login(identifier.trim(), password, rememberMe)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          void this.router.navigateByUrl(this.identityFlow.afterSignIn());
        },
        error: (error: { error?: ApiErrorPayload }) => {
          this.serverError.set(getAuthErrorMessage(error.error));
        },
      });
  }

  async onLanguageChanged(event: Event): Promise<void> {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      await this.localizationService.setLanguage(select.value as SupportedLanguage);
    }
  }

  getServerErrorMessage(): string {
    const error = this.serverError();
    if (!error) {
      return '';
    }

    if (error.startsWith('errors.') || error.startsWith('identity.')) {
      return this.localizationService.translate(error);
    }

    return error;
  }
}

function getAuthErrorMessage(error: ApiErrorPayload | undefined): string {
  const title = error?.code ?? error?.title ?? '';
  if (title === 'Auth.RecoverySupportRequired') {
    return 'identity.supportRequired';
  }

  if (title === 'Auth.InvalidCredentials') {
    return 'errors.auth.invalidCredentials';
  }

  if (title === 'Auth.UserLoginDisabled') {
    return 'errors.auth.userLoginDisabled';
  }

  return 'errors.auth.unableToSignIn';
}
