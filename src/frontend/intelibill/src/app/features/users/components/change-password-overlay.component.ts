import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  EventEmitter,
  Output,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck, LucideEye, LucideEyeOff } from '@lucide/angular';
import { Store } from '@ngrx/store';

import type { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { UsersActions } from '../state/users.actions';
import {
  selectUsersErrorMessage,
  selectUsersLastMutationSucceeded,
  selectUsersLastMutationType,
  selectUsersSubmitting,
} from '../state/users.selectors';

@Component({
  selector: 'app-change-password-overlay',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideCheck,
    LucideEye,
    LucideEyeOff,
    TranslocoPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './change-password-overlay.component.html',
  styleUrl: './change-password-overlay.component.scss',
})
export class ChangePasswordOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly isSubmitting = this.store.selectSignal(selectUsersSubmitting);
  readonly serverError = this.store.selectSignal(selectUsersErrorMessage);
  readonly lastMutationType = this.store.selectSignal(selectUsersLastMutationType);
  readonly lastMutationSucceeded = this.store.selectSignal(selectUsersLastMutationSucceeded);
  readonly isChangePasswordPending = signal(false);

  readonly showCurrent = signal(false);
  readonly showNew = signal(false);
  readonly showConfirm = signal(false);

  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group(
    {
      currentPassword: ['', InputValidators.requiredText()],
      newPassword: ['', InputValidators.password()],
      confirmNewPassword: ['', InputValidators.password()],
    },
    {
      validators: [
        InputValidators.fieldsMatch('newPassword', 'confirmNewPassword', 'passwordMismatch'),
        InputValidators.fieldsDiffer('currentPassword', 'newPassword', 'sameAsCurrent'),
      ],
    },
  );

  constructor() {
    this.form.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    effect(() => {
      const isChangePasswordSuccess =
        this.lastMutationType() === 'change-password' && this.lastMutationSucceeded();
      if (!this.isChangePasswordPending() || !isChangePasswordSuccess || this.isSubmitting()) {
        return;
      }

      this.isChangePasswordPending.set(false);
      this.store.dispatch(UsersActions.clearMutationStatus());
      this.closeRequested.emit();
    });
  }

  ngOnInit(): void {
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onSubmit(): void {
    if (this.isSubmitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const payload = {
      currentPassword: this.form.controls.currentPassword.value,
      newPassword: this.form.controls.newPassword.value,
    };

    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
    this.isChangePasswordPending.set(true);
    this.store.dispatch(UsersActions.changePasswordRequested({ payload }));
  }
}
