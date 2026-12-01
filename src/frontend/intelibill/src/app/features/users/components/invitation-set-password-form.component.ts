import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideEye, LucideEyeOff, LucideShieldCheck } from '@lucide/angular';

import { InputValidators } from '../../../shared/forms/input-validation';

@Component({
  selector: 'app-invitation-set-password-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    LucideEye,
    LucideEyeOff,
    LucideShieldCheck,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './invitation-set-password-form.component.html',
})
export class InvitationSetPasswordFormComponent {
  readonly busy = input(false);
  readonly submitted = output<string>();

  readonly showPassword = signal(false);
  readonly showConfirmPassword = signal(false);

  readonly form = inject(FormBuilder).nonNullable.group(
    {
      password: ['', InputValidators.password()],
      confirmPassword: ['', InputValidators.password()],
    },
    { validators: InputValidators.fieldsMatch('password', 'confirmPassword', 'passwordMismatch') },
  );

  togglePasswordVisibility(): void {
    this.showPassword.update((visible) => !visible);
  }

  toggleConfirmPasswordVisibility(): void {
    this.showConfirmPassword.update((visible) => !visible);
  }

  onSubmit(): void {
    if (this.busy()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const { password } = this.form.getRawValue();
    this.submitted.emit(password);
  }

  reset(): void {
    this.form.reset();
    this.showPassword.set(false);
    this.showConfirmPassword.set(false);
  }
}
