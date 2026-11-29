import {
  Component,
  EventEmitter,
  Input,
  OnChanges,
  OnInit,
  Output,
  SimpleChanges,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Store } from '@ngrx/store';
import { TranslocoPipe } from '@jsverse/transloco';

import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { ProgressSpinnerModule } from 'primeng/progressspinner';

import { AuthService } from '../../../core/auth/auth.service';
import { RootState } from '../../../core/state/app.state';
import { MembershipRole, MembershipStatus, ShopUser } from '../services/user-account.service';
import { UsersActions } from '../state/users.actions';
import {
  selectUsersErrorMessage,
  selectUsersMembershipRefusal,
  selectUsersSubmitting,
} from '../state/users.selectors';

/**
 * Edits one membership in the active shop: role and status, nothing else.
 *
 * The earlier version of this form submitted the member's global email, phone, names and
 * login-enabled flag, which let the owner of one shop take over an account that owned another.
 * Those controls are gone — the account holder changes their own sign-in details — and the
 * membership version read with the row travels back with the change so a stale screen cannot
 * overwrite a newer decision.
 */
@Component({
  selector: 'app-edit-shop-user-overlay',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    InputTextModule,
    ButtonModule,
    ProgressSpinnerModule,
    TranslocoPipe,
  ],
  templateUrl: './edit-shop-user-overlay.component.html',
  styleUrl: './edit-shop-user-overlay.component.scss',
})
export class EditShopUserOverlayComponent implements OnInit, OnChanges {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly authService = inject(AuthService);

  readonly isSubmitting = this.store.selectSignal(selectUsersSubmitting);
  private readonly sharedError = this.store.selectSignal(selectUsersErrorMessage);
  private readonly refusal = this.store.selectSignal(selectUsersMembershipRefusal);
  private readonly editedUserId = signal<string | null>(null);

  readonly activeShopId = computed(() => this.authService.session()?.activeShopId ?? null);
  /** A seat refusal is shown only by the edit it answered, in the shop it was sent for. */
  private readonly ownRefusal = computed(() => {
    const refusal = this.refusal();
    return refusal && refusal.shopId === this.activeShopId() && refusal.userId === this.editedUserId()
      ? refusal
      : null;
  });
  readonly serverError = computed(() => {
    const refusal = this.ownRefusal();
    if (!refusal) return this.sharedError();
    return refusal.memberCapacity
      ? 'errors.users.memberCapacityReached'
      : 'errors.users.memberCapacityReachedNoDetail';
  });
  /** Owner-only seat usage from a refused reinstatement; the row itself keeps its saved status. */
  readonly serverErrorParams = computed(() => this.ownRefusal()?.memberCapacity ?? {});
  readonly activeShopName = computed(() => {
    const session = this.authService.session();
    return session?.shops.find((shop) => shop.shopId === session.activeShopId)?.shopName ?? '';
  });
  readonly memberName = computed(() => `${this.user?.firstName ?? ''} ${this.user?.lastName ?? ''}`.trim());

  @Input({ required: true }) user!: ShopUser;
  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group({
    role: ['Manager' as MembershipRole, [Validators.required]],
    status: ['Active' as MembershipStatus, [Validators.required]],
  });

  ngOnInit(): void {
    this.editedUserId.set(this.user?.userId ?? null);
    this.patchFormFromUser();
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!changes['user']) {
      return;
    }

    const previous = this.editedUserId();
    this.editedUserId.set(this.user?.userId ?? null);
    if (previous !== null && previous !== this.editedUserId()) {
      this.store.dispatch(UsersActions.clearMembershipRefusal());
    }
    this.patchFormFromUser();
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
      UsersActions.updateMembershipRequested({
        shopId,
        userId: this.user.userId,
        payload: {
          role: this.form.controls.role.value,
          status: this.form.controls.status.value,
          expectedVersion: this.user.membershipVersion ?? 0,
        },
      }),
    );
  }

  private patchFormFromUser(): void {
    if (!this.user) {
      return;
    }

    this.form.patchValue({
      role: this.user.role.trim().toLowerCase() === 'manager' ? 'Manager' : 'Staff',
      status: normalizeStatus(this.user.status),
    });
  }
}

function normalizeStatus(status: string | undefined): MembershipStatus {
  switch ((status ?? '').trim().toLowerCase()) {
    case 'suspended':
      return 'Suspended';
    case 'removed':
      return 'Removed';
    default:
      return 'Active';
  }
}
