import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideGlobe, LucideSend } from '@lucide/angular';
import { Store } from '@ngrx/store';

import { AuthService } from '../../../core/auth/auth.service';
import { NATIVE_LANGUAGE_NAMES, SupportedLanguage } from '../../../core/i18n/language.constants';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { RootState } from '../../../core/state/app.state';
import { AuthKitStylesComponent } from '../../../shared/styles/ui-kit/auth-kit-styles.component';

@Component({
  selector: 'app-forgot-password-page',
  standalone: true,
  imports: [
    AuthKitStylesComponent,
    ReactiveFormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbThemeToggleComponent,
    LucideArrowLeft,
    LucideGlobe,
    LucideSend,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './forgot-password-page.component.html',
  styleUrl: './forgot-password-page.component.scss',
})
export class ForgotPasswordPageComponent implements OnInit {
  private readonly authService = inject(AuthService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly localizationService = inject(LocalizationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly isLoading = this.store.selectSignal((state) => state.httpUi.pendingRequests > 0);
  readonly supportedLanguages = this.localizationService.supportedLanguages;
  readonly currentLanguage = this.localizationService.currentLanguage;
  readonly nativeLanguageNames = NATIVE_LANGUAGE_NAMES;

  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);

  readonly form = this.formBuilder.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
  });

  ngOnInit(): void {
    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.successMessage.set(null);
      this.errorMessage.set(null);
    });
  }

  onSubmit(): void {
    const email = this.form.controls.email.value.trim();
    this.form.controls.email.setValue(email, { emitEvent: false });

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.successMessage.set(null);
    this.errorMessage.set(null);

    this.authService
      .requestPasswordReset(email)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.form.controls.email.setValue('', { emitEvent: false });
          this.form.markAsPristine();
          this.form.markAsUntouched();
          this.successMessage.set('auth.forgotPassword.successMessage');
        },
        error: (error: { status?: number }) => {
          this.successMessage.set(null);
          if (error.status === 503) {
            this.errorMessage.set('identity.deliveryUnavailable');
          } else if (error.status === 429) {
            this.errorMessage.set('auth.forgotPassword.rateLimitMessage');
          } else {
            this.errorMessage.set('auth.forgotPassword.errorMessage');
          }
        },
      });
  }

  async onLanguageChanged(event: Event): Promise<void> {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      await this.localizationService.setLanguage(select.value as SupportedLanguage);
    }
  }
}
