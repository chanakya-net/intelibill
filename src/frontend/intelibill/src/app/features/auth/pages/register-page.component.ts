import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideGlobe, LucideMail, LucideSend, LucideUserPlus } from '@lucide/angular';
import { Store } from '@ngrx/store';

import { NATIVE_LANGUAGE_NAMES, SupportedLanguage } from '../../../core/i18n/language.constants';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { AuthKitStylesComponent } from '../../../shared/styles/ui-kit/auth-kit-styles.component';
import { RegisterActions } from '../state/register.actions';
import {
  selectRegisterAccepted,
  selectRegisterEmail,
  selectRegisterErrorMessage,
  selectRegisterSubmitting,
} from '../state/register.selectors';

@Component({
  selector: 'app-register-page',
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
    LucideMail,
    LucideSend,
    LucideUserPlus,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './register-page.component.html',
  styleUrl: './register-page.component.scss',
})
export class RegisterPageComponent implements OnInit {
  private readonly store = inject(Store<RootState>);
  private readonly localizationService = inject(LocalizationService);

  readonly serverError = this.store.selectSignal(selectRegisterErrorMessage);
  readonly isSubmitting = this.store.selectSignal(selectRegisterSubmitting);
  readonly accepted = this.store.selectSignal(selectRegisterAccepted);
  readonly email = this.store.selectSignal(selectRegisterEmail);
  readonly supportedLanguages = this.localizationService.supportedLanguages;
  readonly currentLanguage = this.localizationService.currentLanguage;
  readonly nativeLanguageNames = NATIVE_LANGUAGE_NAMES;
  readonly form = inject(FormBuilder).nonNullable.group({ email: ['', InputValidators.email()] });

  ngOnInit(): void {
    this.store.dispatch(RegisterActions.clearError());
  }

  onSubmit(): void {
    if (this.isSubmitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.store.dispatch(RegisterActions.requested({ email: this.form.controls.email.value.trim() }));
  }

  onResend(): void {
    if (!this.isSubmitting()) {
      this.store.dispatch(RegisterActions.requested({ email: this.email() }));
    }
  }

  onStartOver(): void {
    this.store.dispatch(RegisterActions.reset());
  }

  async onLanguageChanged(event: Event): Promise<void> {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      await this.localizationService.setLanguage(select.value as SupportedLanguage);
    }
  }
}
