import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  ViewChild,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideBan } from '@lucide/angular';
import { DialogModule } from 'primeng/dialog';

import { AuthService } from '../../../../core/auth/auth.service';
import type { LocalizedError } from '../../../../core/i18n/api-error-message.service';
import { TillPendingActionsComponent } from '../../../tills/components/till-pending-actions.component';
import { TillPostingFieldsComponent } from '../../../tills/components/till-posting-fields.component';
import type { SaleDto, SaleReturnDto } from '../../services/sale.models';
import { SalesFacade } from '../../state/sales.facade';

@Component({
  selector: 'app-sale-void-return-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    DialogModule,
    FormsModule,
    IbButtonDirective,
    LucideBan,
    TillPendingActionsComponent,
    TillPostingFieldsComponent,
    TranslocoPipe,
  ],
  templateUrl: './sale-void-return-dialog.component.html',
  styleUrl: './sale-void-return-dialog.component.scss',
})
export class SaleVoidReturnDialogComponent {
  @ViewChild(TillPostingFieldsComponent) tillFields!: TillPostingFieldsComponent;
  private readonly salesFacade = inject(SalesFacade);
  private readonly authService = inject(AuthService);

  readonly tillLocked = signal(false);
  readonly isVisible = signal(false);

  @Input()
  set visible(value: boolean) {
    this.isVisible.set(value);
  }
  get visible(): boolean {
    return this.isVisible();
  }
  @Output() readonly visibleChange = new EventEmitter<boolean>();

  readonly saleInput = signal<SaleDto | null>(null);

  @Input()
  set sale(value: SaleDto | null) {
    this.saleInput.set(value);
  }
  get sale(): SaleDto | null {
    return this.saleInput();
  }

  readonly saleReturnInput = signal<SaleReturnDto | null>(null);

  @Input()
  set saleReturn(value: SaleReturnDto | null) {
    this.saleReturnInput.set(value);
  }
  get saleReturn(): SaleReturnDto | null {
    return this.saleReturnInput();
  }

  readonly isSubmitting = this.salesFacade.submitting;
  readonly previewError = this.salesFacade.returnPreviewErrorMessage;
  readonly previewLocalizedError =
    this.salesFacade.returnPreviewLocalizedError ?? signal<LocalizedError | undefined>(undefined);
  readonly validationMessages = signal<readonly string[]>([]);
  readonly voidReason = signal('');

  readonly activeShopRole = computed(() => {
    const session = this.authService.session();
    if (!session) {
      return '';
    }
    const activeShop =
      session.shops.find((shop) => shop.shopId === session.activeShopId) ??
      session.shops.find((shop) => shop.isDefault);
    return activeShop?.role ?? '';
  });

  readonly canSubmitReturns = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  constructor() {
    effect(() => {
      if (!this.isVisible()) {
        return;
      }
      if (!this.salesFacade.lastMutationSucceeded()) {
        return;
      }
      if (this.salesFacade.lastMutationType() !== 'void-return') {
        return;
      }

      this.close();
      this.salesFacade.clearMutationStatus();
    });
  }

  close(): void {
    this.visibleChange.emit(false);
    this.voidReason.set('');
    this.validationMessages.set([]);
  }

  updateVoidReason(reason: string): void {
    this.voidReason.set(reason);
  }

  submit(): void {
    if (this.tillLocked()) {
      return;
    }
    const sale = this.saleInput();
    const saleReturn = this.saleReturnInput();
    if (!sale || !saleReturn) {
      return;
    }
    if (!this.canSubmitReturns() || saleReturn.isVoided) {
      return;
    }

    const reason = this.normalizeOptional(this.voidReason());
    if (!reason) {
      this.validationMessages.set(['sales.returns.void.reasonRequired']);
      return;
    }

    let fields;
    try {
      fields = this.tillFields.fields(saleReturn.refundTender?.appliedAmount ?? 0);
    } catch {
      this.validationMessages.set(['tills.evidenceRequired']);
      return;
    }
    this.salesFacade.voidSaleReturn(sale.saleId, saleReturn.saleReturnId, {
      reason,
      ...fields,
      ...(this.tillFields.context.enabled() ? { tillParentSaleId: sale.saleId } : {}),
    });
  }

  private normalizeOptional(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }
}
