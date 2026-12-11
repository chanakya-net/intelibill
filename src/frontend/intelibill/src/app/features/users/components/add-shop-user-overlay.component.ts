import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  EventEmitter,
  Output,
  computed,
  inject,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSend } from '@lucide/angular';
import { Store } from '@ngrx/store';

import { AuthService } from '../../../core/auth/auth.service';
import type { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { UsersActions } from '../state/users.actions';
import { selectUsersErrorMessage, selectUsersSubmitting } from '../state/users.selectors';

/**
 * Invites someone to the active shop. The owner chooses an address and a role and nothing else:
 * the invited person creates or signs in to their own account, chooses their own password, and
 * accepts from there. There is deliberately no password or recovery field on this form.
 */
@Component({
  selector: 'app-add-shop-user-overlay',
  standalone: true,
  imports: [ReactiveFormsModule, IbButtonDirective, IbDialogComponent, IbErrorBannerComponent, LucideSend, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './add-shop-user-overlay.component.html',
  styleUrl: './add-shop-user-overlay.component.scss',
})
export class AddShopUserOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly authService = inject(AuthService);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly isSubmitting = this.store.selectSignal(selectUsersSubmitting);
  readonly serverError = this.store.selectSignal(selectUsersErrorMessage);

  readonly activeShopId = computed(() => this.authService.session()?.activeShopId ?? null);
  readonly activeShopName = computed(() => {
    const session = this.authService.session();
    return session?.shops.find((shop) => shop.shopId === session.activeShopId)?.shopName ?? '';
  });

  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group({
    email: ['', InputValidators.email()],
    role: ['Manager' as 'Manager' | 'Staff', [Validators.required]],
  });

  constructor() {
    this.form.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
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
    const shopId = this.activeShopId();
    if (!shopId) {
      return;
    }

    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
    this.store.dispatch(
      UsersActions.inviteMemberRequested({
        shopId,
        payload: {
          email: this.form.controls.email.value.trim().toLowerCase(),
          role: this.form.controls.role.value,
        },
      }),
    );
  }
}
