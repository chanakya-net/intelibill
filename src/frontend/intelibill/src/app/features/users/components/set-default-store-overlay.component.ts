import { type OnInit, ChangeDetectionStrategy, Component, EventEmitter, Input, Output, effect, inject, signal } from '@angular/core';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck, LucideStore } from '@lucide/angular';
import { Store } from '@ngrx/store';

import type { UserShop } from '../../../core/auth/auth.models';
import type { RootState } from '../../../core/state/app.state';
import { ShopsActions } from '../../shops/state/shops.actions';
import {
  selectShopsErrorMessage,
  selectShopsLastMutationSucceeded,
  selectShopsLastMutationType,
  selectShopsSubmitting,
} from '../../shops/state/shops.selectors';

@Component({
  selector: 'app-set-default-store-overlay',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    IbTagComponent,
    LucideCheck,
    LucideStore,
    TranslocoPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './set-default-store-overlay.component.html',
  styleUrl: './set-default-store-overlay.component.scss',
})
export class SetDefaultStoreOverlayComponent implements OnInit {
  private readonly store = inject(Store<RootState>);

  readonly isSubmitting = this.store.selectSignal(selectShopsSubmitting);
  readonly serverError = this.store.selectSignal(selectShopsErrorMessage);
  readonly lastMutationType = this.store.selectSignal(selectShopsLastMutationType);
  readonly lastMutationSucceeded = this.store.selectSignal(selectShopsLastMutationSucceeded);
  readonly isSetDefaultPending = signal(false);

  @Input({ required: true }) shops: readonly UserShop[] = [];
  @Input() activeShopId: string | null = null;
  @Output() readonly closeRequested = new EventEmitter<void>();

  constructor() {
    effect(() => {
      const isSetDefaultSuccess = this.lastMutationType() === 'set-default' && this.lastMutationSucceeded();
      if (!this.isSetDefaultPending() || !isSetDefaultSuccess || this.isSubmitting()) {
        return;
      }

      this.isSetDefaultPending.set(false);
      this.store.dispatch(ShopsActions.clearMutationStatus());
      this.closeRequested.emit();
    });
  }

  ngOnInit(): void {
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onSetDefault(shopId: string): void {
    if (this.isSubmitting()) {
      return;
    }
    if (shopId === this.activeShopId) {
      this.closeRequested.emit();
      return;
    }

    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isSetDefaultPending.set(true);
    this.store.dispatch(ShopsActions.setDefaultShopRequested({ shopId }));
  }
}
