import {
  type OnChanges,
  type OnInit,
  type SimpleChanges,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck } from '@lucide/angular';
import { Store } from '@ngrx/store';

import { AuthService } from '../../../core/auth/auth.service';
import type { RootState } from '../../../core/state/app.state';
import type { MembershipRole, MembershipStatus, ShopUser } from '../services/user-account.service';
import { UsersActions } from '../state/users.actions';
import {
  selectUsersErrorMessage,
  selectUsersMembershipRefusal,
  selectUsersSubmitting,
} from '../state/users.selectors';

/**
 * Edits one membership in the active shop: role and status, nothing else.
 */
@Component({
  selector: 'app-edit-shop-user-overlay',
  standalone: true,
  imports: [ReactiveFormsModule, IbButtonDirective, IbDialogComponent, LucideCheck, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './edit-shop-user-overlay.component.html',
  styleUrl: './edit-shop-user-overlay.component.scss',
})
export class EditShopUserOverlayComponent implements OnInit, OnChanges {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly authService = inject(AuthService);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly isSubmitting = this.store.selectSignal(selectUsersSubmitting);
  private readonly sharedError = this.store.selectSignal(selectUsersErrorMessage);
  private readonly refusal = this.store.selectSignal(selectUsersMembershipRefusal);
  private readonly editedUser = signal<ShopUser | null>(null);
  private readonly editedUserId = computed(() => this.editedUser()?.userId ?? null);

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
    if (!refusal) {
      return this.sharedError();
    }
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
  readonly memberName = computed(() => {
    const target = this.editedUser() ?? this.user;
    const fullName = `${target?.firstName ?? ''} ${target?.lastName ?? ''}`.trim();
    return fullName || target?.email?.trim() || target?.phoneNumber?.trim() || '';
  });

  @Input({ required: true }) user!: ShopUser;
  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group({
    role: ['Manager' as MembershipRole, [Validators.required]],
    status: ['Active' as MembershipStatus, [Validators.required]],
  });

  constructor() {
    this.form.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
  }

  ngOnInit(): void {
    this.editedUser.set(this.user ?? null);
    this.patchFormFromUser();
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(UsersActions.clearMutationStatus());
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!changes['user']) {
      return;
    }
    const previous = this.editedUserId();
    this.editedUser.set(this.user ?? null);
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
