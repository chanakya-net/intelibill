import { type OnInit, ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective, IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideEye, LucideEyeOff, LucideGlobe, LucideKeyRound } from '@lucide/angular';
import { Store } from '@ngrx/store';

import type { ApiErrorPayload } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { NATIVE_LANGUAGE_NAMES } from '../../../core/i18n/language.constants';
import { LocalizationService } from '../../../core/i18n/localization.service';
import type { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { AuthKitStylesComponent } from '../../../shared/styles/ui-kit/auth-kit-styles.component';

@Component({
  selector: 'app-reset-password-page',
  standalone: true,
  imports: [
    AuthKitStylesComponent,
    ReactiveFormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbThemeToggleComponent,
    LucideArrowLeft,
    LucideEye,
    LucideEyeOff,
    LucideGlobe,
    LucideKeyRound,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './reset-password-page.component.html',
  styleUrl: './reset-password-page.component.scss',
})
export class ResetPasswordPageComponent implements OnInit {
  private readonly authService = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly localizationService = inject(LocalizationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly isLoading = this.store.selectSignal((state) => state.httpUi.pendingRequests > 0);
  readonly supportedLanguages = this.localizationService.supportedLanguages;
  readonly currentLanguage = this.localizationService.currentLanguage;
  readonly nativeLanguageNames = NATIVE_LANGUAGE_NAMES;

  readonly showPassword = signal(false);
  readonly showConfirmPassword = signal(false);
  readonly errorMessage = signal<string | null>(null);
  private readonly resetEmail = signal<string | null>(null);
  private readonly resetToken = signal<string | null>(null);
  private readonly linkValid = signal(true);
  readonly canSubmit = computed(() => !!this.resetEmail() && !!this.resetToken() && this.linkValid());

  readonly form = this.formBuilder.nonNullable.group(
    {
      password: ['', InputValidators.password()],
      confirmPassword: ['', InputValidators.password()],
    },
    { validators: InputValidators.fieldsMatch('password', 'confirmPassword', 'passwordMismatch') },
  );

  ngOnInit(): void {
    const queryParamMap = this.route.snapshot.queryParamMap;
    const email = queryParamMap.get('email')?.trim() ?? '';
    const token = queryParamMap.get('token')?.trim() ?? '';

    this.resetEmail.set(email || null);
    this.resetToken.set(token || null);

    if (!email || !token) {
      this.invalidateLink();
    }
  }

  togglePasswordVisibility(): void {
    this.showPassword.update((visible) => !visible);
  }

  toggleConfirmPasswordVisibility(): void {
    this.showConfirmPassword.update((visible) => !visible);
  }

  onSubmit(): void {
    const email = this.resetEmail();
    const token = this.resetToken();
    if (!this.canSubmit() || this.form.invalid || !email || !token) {
      this.form.markAllAsTouched();
      return;
    }

    this.errorMessage.set(null);

    this.authService
      .resetPassword(email, token, this.form.controls.password.value)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          void this.router.navigate(['/login'], {
            queryParams: { passwordReset: 'success' },
          });
        },
        error: (error: { status?: number; error?: ApiErrorPayload }) => {
          if (error.status === 429) {
            this.errorMessage.set('auth.resetPassword.rateLimitMessage');
            return;
          }

          if (error.status === 401 || error.error?.title === 'Auth.InvalidPasswordResetToken') {
            this.invalidateLink();
            return;
          }

          this.errorMessage.set('auth.resetPassword.invalidLinkMessage');
        },
      });
  }

  async onLanguageChanged(event: Event): Promise<void> {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      await this.localizationService.setLanguage(select.value);
    }
  }

  private invalidateLink(): void {
    this.linkValid.set(false);
    this.errorMessage.set('auth.resetPassword.invalidLinkMessage');
  }
}
