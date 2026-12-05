import type { LocalizedError } from '../../../../core/i18n/api-error-message.service';
import { TillPendingActionsComponent } from '../../../tills/components/till-pending-actions.component';
import { ViewChild } from '@angular/core';
import { TillPostingFieldsComponent } from '../../../tills/components/till-posting-fields.component';
import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideCheck, LucidePrinter, LucideRefreshCw } from '@lucide/angular';
import { merge, scan } from 'rxjs';
import { AuthService } from '../../../../core/auth/auth.service';
import {
  RETURN_PAYOUT_DESTINATION_OPTIONS,
  ReturnPayoutDestination,
  SALE_RETURN_CONDITIONS,
  mapPayoutDestinationSelectionToReturnPayoutDestination,
} from '../../services/sale.models';
import type {
  PreviewSaleReturnRequest,
  RecordSaleReturnRequest,
  SaleReturnCreditNoteSummaryDto,
  SaleDto,
  SaleItemDto,
  SaleReturnCondition,
} from '../../services/sale.models';
import { requiresSaleReturnSourceRefresh } from '../../utils/sale-return-source-errors';
import { SalesFacade } from '../../state/sales.facade';
import {
  fitsQuantityScale,
  normalizeQuantity,
  quantityScaleOf,
  quantityStep,
} from '../../../../shared/quantity/quantity-input';

interface ReturnLineDraft {
  readonly saleItemId: string;
  readonly selected: boolean;
  readonly quantity: number;
  readonly condition: SaleReturnCondition | null;
  readonly approvedRefundAmount: number | null;
  readonly notes: string;
}

interface ReturnLineAriaLabels {
  readonly select: string;
  readonly quantity: string;
  readonly decrease: string;
  readonly increase: string;
}

@Component({
  selector: 'app-sale-return-preview-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    TillPendingActionsComponent,
    TillPostingFieldsComponent,
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbDialogComponent,
    LucideCheck,
    LucidePrinter,
    LucideRefreshCw,
    TranslocoPipe,
  ],
  templateUrl: './sale-return-preview-dialog.component.html',
  styleUrl: './sale-return-preview-dialog.component.scss',
})
export class SaleReturnPreviewDialogComponent {
  @ViewChild(TillPostingFieldsComponent) tillFields!: TillPostingFieldsComponent;
  private tillIntentId = crypto.randomUUID();
  readonly tillLocked = signal(false);
  private readonly salesFacade = inject(SalesFacade);
  private readonly authService = inject(AuthService);
  private readonly transloco = inject(TranslocoService);
  private readonly translationTick = toSignal(
    merge(this.transloco.langChanges$, this.transloco.events$).pipe(scan((count) => count + 1, 0)),
    { initialValue: 0 },
  );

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
  @Input() currency = 'INR';

  readonly returnPreview = computed(() => {
    const preview = this.salesFacade.returnPreview();
    return preview?.saleId === this.saleInput()?.saleId ? preview : null;
  });
  readonly isPreviewLoading = this.salesFacade.loadingReturnPreview;
  readonly isSubmitting = this.salesFacade.submitting;
  readonly previewError = this.salesFacade.returnPreviewErrorMessage;
  readonly previewLocalizedError = this.salesFacade.returnPreviewLocalizedError ?? signal<LocalizedError | undefined>(undefined);

  readonly returnDrafts = signal<readonly ReturnLineDraft[]>([]);
  readonly validationMessages = signal<readonly string[]>([]);
  readonly dueReductionOverrideAmount = signal<number | null>(null);
  readonly dueOverrideReason = signal('');
  readonly dueOverrideConfirmed = signal(false);
  readonly payoutDestination = signal<number | null>(null);
  readonly creditNoteExpiryMode = signal<'NoExpiry' | '30Days' | '60Days' | '90Days' | 'Custom'>(
    'NoExpiry',
  );
  readonly creditNoteExpiryDate = signal<string | null>(null);
  readonly recordedCreditNoteSummary = signal<SaleReturnCreditNoteSummaryDto | null>(null);
  readonly submittedReturnIds = signal<readonly string[]>([]);
  readonly submittedPayoutDestination = signal<ReturnPayoutDestination | null>(null);

  get returnConditionOptions() { return SALE_RETURN_CONDITIONS.map(option => ({ ...option, label: this.transloco.translate(option.labelKey) })); }
  get payoutDestinationOptions() { return RETURN_PAYOUT_DESTINATION_OPTIONS.map(option => ({ ...option, label: this.transloco.translate(option.labelKey) })); }

  readonly creditNoteExpiryOptions = [
    { labelKey: 'sales.returns.preview.creditNoteExpiryNoExpiry', value: 'NoExpiry' },
    { labelKey: 'sales.returns.preview.creditNoteExpiry30Days', value: '30Days' },
    { labelKey: 'sales.returns.preview.creditNoteExpiry60Days', value: '60Days' },
    { labelKey: 'sales.returns.preview.creditNoteExpiry90Days', value: '90Days' },
    { labelKey: 'sales.returns.preview.creditNoteExpiryCustom', value: 'Custom' },
  ];

  readonly activeShopRole = computed(() => {
    const session = this.authService.session();
    if (!session) return '';

    const activeShop = session.shops.find((shop) => shop.shopId === session.activeShopId);

    return activeShop?.role ?? '';
  });

  readonly returnableItems = computed(
    () => this.saleInput()?.items.filter((item) => item.returnableQuantity > 0) ?? [],
  );

  readonly lineAriaLabels = computed<Readonly<Record<string, ReturnLineAriaLabels>>>(() => {
    this.translationTick();
    const items = this.saleInput()?.items ?? [];
    const fallbackItem = this.transloco.translate('sales.detail.unknownItem');
    const labels: Record<string, ReturnLineAriaLabels> = {};
    for (let index = 0; index < items.length; index += 1) {
      const item = items[index];
      const params = {
        item: item.itemName || fallbackItem,
        line: index + 1,
      };
      labels[item.saleItemId] = {
        select: this.transloco.translate('sales.returns.preview.selectLineFor', params),
        quantity: this.transloco.translate('sales.returns.preview.quantityToReturnFor', params),
        decrease: this.transloco.translate('sales.returns.preview.decreaseQuantityFor', params),
        increase: this.transloco.translate('sales.returns.preview.increaseQuantityFor', params),
      };
    }
    return labels;
  });

  readonly canPreviewReturns = computed(() => {
    const role = this.activeShopRole().toLowerCase();
    return this.saleInput()?.status !== 'Cancelled' &&
      ['owner', 'manager', 'staff'].includes(role) && this.returnableItems().length > 0;
  });

  readonly hasFinancialAccess = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );
  readonly canSubmitReturns = computed(() => this.canPreviewReturns() && this.hasFinancialAccess());
  readonly sourceNeedsRefresh = computed(() => requiresSaleReturnSourceRefresh(this.previewError()));
  readonly canRecordPreview = computed(() =>
    this.canSubmitReturns() && this.returnPreview()?.hasFinancialAccess === true &&
    !this.sourceNeedsRefresh() && !this.isSubmitting() && !this.tillLocked() &&
    this.selectedLineCount() > 0 && this.selectedDrafts().every((draft) =>
      this.returnableItems().some((line) => line.saleItemId === draft.saleItemId && draft.quantity <= line.returnableQuantity),
    ),
  );

  readonly selectedDrafts = computed(() => this.returnDrafts().filter((draft) => draft.selected));

  readonly selectedLineCount = computed(() => this.selectedDrafts().length);

  readonly selectedRefundTotal = computed(() =>
    this.selectedDrafts().reduce((sum, draft) => sum + (draft.approvedRefundAmount ?? 0), 0),
  );

  readonly selectedTaxReversalTotal = computed(() => {
    const sale = this.saleInput();
    if (!sale) return 0;

    return this.selectedDrafts().reduce((sum, draft) => {
      const item = sale.items.find((line) => line.saleItemId === draft.saleItemId);
      return item ? sum + this.getTaxReversalAmount(item, draft.quantity) : sum;
    }, 0);
  });

  readonly selectedItemRefundTotal = computed(() =>
    Math.max(0, this.selectedRefundTotal() - this.selectedTaxReversalTotal()),
  );

  readonly displayedRefundTotal = computed(
    () => this.returnPreview()?.financial?.totalRefundAmount ?? this.selectedRefundTotal(),
  );

  readonly displayedTaxReversalTotal = computed(
    () => this.returnPreview()?.financial?.totalTaxAmount ?? this.selectedTaxReversalTotal(),
  );

  readonly displayedItemRefundTotal = computed(() =>
    Math.max(0, this.displayedRefundTotal() - this.displayedTaxReversalTotal()),
  );

  constructor() {
    effect(() => {
      if (!this.isVisible() || !this.saleInput()) return;
      if (!this.canPreviewReturns()) return;

      if (this.returnDrafts().length > 0) return;
      this.initializeDrafts();
    });

    effect(() => {
      if (!this.isVisible()) return;
      if (!this.salesFacade.lastMutationSucceeded()) return;

      if (this.salesFacade.lastMutationType() === 'record-return') {
        if (this.submittedPayoutDestination() !== ReturnPayoutDestination.CreditNote) {
          this.close();
          this.salesFacade.clearMutationStatus();
          return;
        }

        const creditNoteSummary = this.getRecordedCreditNoteSummary();
        if (creditNoteSummary) {
          this.recordedCreditNoteSummary.set(creditNoteSummary);
        } else {
          this.close();
        }
        this.salesFacade.clearMutationStatus();
        return;
      }
    });
  }

  close(): void {
    this.visibleChange.emit(false);
    this.tillIntentId = crypto.randomUUID();
    this.validationMessages.set([]);
    this.dueOverrideConfirmed.set(false);
    this.payoutDestination.set(null);
    this.creditNoteExpiryMode.set('NoExpiry');
    this.creditNoteExpiryDate.set(null);
    this.recordedCreditNoteSummary.set(null);
    this.submittedReturnIds.set([]);
    this.submittedPayoutDestination.set(null);
    this.salesFacade.clearSaleReturnPreview();
    this.returnDrafts.set([]);
  }

  toggleReturnLine(item: SaleItemDto, selected: boolean): void {
    this.updateDraft(item.saleItemId, (draft) => ({
      ...draft,
      selected,
      quantity: selected ? item.returnableQuantity : 0,
      approvedRefundAmount:
        selected && this.hasFinancialAccess()
          ? this.getMaxRefundAmount(item, item.returnableQuantity)
          : null,
      condition: selected ? (item.lineType === 'Service' ? null : draft.condition) : null,
      notes: selected ? draft.notes : '',
    }));

    this.clearEditablePreview();
  }

  updateReturnQuantity(item: SaleItemDto, quantity: number | string | null): void {
    const typed = Number(quantity);
    // A typed quantity is kept as typed, whether the unit can hold it and whether the line has that much to return:
    // validation refuses what is wrong, nothing is rounded or clamped. Empty or not a number reads as none.
    const normalizedQuantity =
      quantity !== null && quantity !== '' && Number.isFinite(typed) && typed >= 0 ? typed : 0;
    const maxRefund = this.getMaxRefundAmount(item, normalizedQuantity);

    this.updateDraft(item.saleItemId, (draft) => ({
      ...draft,
      quantity: normalizedQuantity,
      approvedRefundAmount:
        draft.selected && this.hasFinancialAccess()
          ? this.clampNumber(draft.approvedRefundAmount ?? maxRefund, 0, maxRefund)
          : null,
    }));

    this.clearEditablePreview();
  }

  updateReturnCondition(item: SaleItemDto, condition: SaleReturnCondition | null): void {
    this.updateDraft(item.saleItemId, (draft) => ({
      ...draft,
      condition,
    }));

    this.clearEditablePreview();
  }

  updateRefundAmount(item: SaleItemDto, refundAmount: number | string | null): void {
    const draft = this.getDraft(item.saleItemId);
    const maxRefund = this.getMaxRefundAmount(item, draft?.quantity ?? item.returnableQuantity);

    this.updateDraft(item.saleItemId, (existing) => ({
      ...existing,
      approvedRefundAmount: this.clampNumber(Number(refundAmount), 0, maxRefund),
    }));

    this.clearEditablePreview();
  }

  updateNotes(item: SaleItemDto, notes: string): void {
    this.updateDraft(item.saleItemId, (draft) => ({
      ...draft,
      notes,
    }));

    this.clearEditablePreview();
  }

  updateDueReductionOverride(value: number | string | null): void {
    const normalized =
      value === '' || value === null
        ? null
        : this.clampNumber(Number(value), 0, Number.MAX_SAFE_INTEGER);

    this.dueReductionOverrideAmount.set(normalized);
    this.dueOverrideConfirmed.set(false);
    this.clearEditablePreview();
  }

  updateDueOverrideReason(value: string): void {
    this.dueOverrideReason.set(value);
    this.clearEditablePreview();
  }

  refreshSource(): void {
    const sale = this.saleInput();
    if (!sale || !this.sourceNeedsRefresh()) return;
    this.close();
    this.salesFacade.loadSaleDetail(sale.saleId);
  }

  private clearEditablePreview(): void {
    if (!this.sourceNeedsRefresh()) this.salesFacade.clearSaleReturnPreview();
  }

  previewReturn(): void {
    const sale = this.saleInput();
    if (!sale || !this.canPreviewReturns() || this.sourceNeedsRefresh()) return;

    const errors = this.validateReturnDrafts();
    this.validationMessages.set(errors);

    if (errors.length > 0) {
      this.clearEditablePreview();
      return;
    }

    const payload: PreviewSaleReturnRequest = {
      dueReductionOverrideAmount: this.hasFinancialAccess()
        ? this.dueReductionOverrideAmount()
        : null,
      dueOverrideReason: this.hasFinancialAccess()
        ? this.normalizeOptional(this.dueOverrideReason())
        : null,
      items: this.selectedDrafts().map((draft) => ({
        saleItemId: draft.saleItemId,
        quantity: draft.quantity,
        lineType: this.getLineType(draft.saleItemId),
        condition: this.getRequestedCondition(draft.saleItemId, draft.condition),
        approvedRefundAmount: this.hasFinancialAccess() ? draft.approvedRefundAmount : null,
        notes: this.normalizeOptional(draft.notes),
      })),
    };

    this.salesFacade.previewSaleReturn(sale.saleId, payload);
  }

  updatePayoutDestination(destination: number | null): void {
    this.payoutDestination.set(destination);
  }

  updateCreditNoteExpiryMode(mode: 'NoExpiry' | '30Days' | '60Days' | '90Days' | 'Custom'): void {
    this.creditNoteExpiryMode.set(mode);
    if (mode !== 'Custom') {
      this.creditNoteExpiryDate.set(null);
    }
  }

  updateCreditNoteExpiryDate(date: string | null): void {
    this.creditNoteExpiryDate.set(date);
  }

  updateDueOverrideConfirmed(confirmed: boolean): void {
    this.dueOverrideConfirmed.set(confirmed);
  }

  printRecordedCreditNote(): void {
    const creditNote = this.recordedCreditNoteSummary();
    if (!creditNote) return;

    window.open(this.getCreditNotePrintUrl(creditNote.code), '_blank');
  }

  submitReturn(): void {
    const sale = this.saleInput();
    if (!sale || !this.canRecordPreview()) return;

    const errors = this.validateSubmit();
    this.validationMessages.set(errors);
    if (errors.length > 0) return;

    this.submittedReturnIds.set(sale.returns.map((saleReturn) => saleReturn.saleReturnId));
    this.submittedPayoutDestination.set(
      this.mapSelectedPayoutDestination(this.payoutDestination()),
    );

    const isCreditNote =
      this.mapSelectedPayoutDestination(this.payoutDestination()) ===
      ReturnPayoutDestination.CreditNote;

    const payload = {
      payoutDestination:
        (this.returnPreview()?.financial?.payoutAmount ?? 0) > 0
          ? this.mapSelectedPayoutDestination(this.payoutDestination())
          : null,
      dueReductionOverrideAmount: this.dueReductionOverrideAmount(),
      dueOverrideReason: this.normalizeOptional(this.dueOverrideReason()),
      notes: null,
      items: this.selectedDrafts().map((draft) => ({
        saleItemId: draft.saleItemId,
        quantity: draft.quantity,
        lineType: this.getLineType(draft.saleItemId),
        condition: this.getRequestedCondition(draft.saleItemId, draft.condition),
        approvedRefundAmount: draft.approvedRefundAmount,
        notes: this.normalizeOptional(draft.notes),
      })),
      ...(isCreditNote && {
        creditNoteExpiresAt: this.computeCreditNoteExpiresAt(),
      }),
    } as unknown as RecordSaleReturnRequest;

    try {
      Object.assign(
        payload,
        this.tillFields.refundFields(
          this.returnPreview()?.financial?.payoutAmount ?? 0,
          payload.payoutDestination === ReturnPayoutDestination.Refund,
        ),
      );
    } catch {
      this.validationMessages.set(['tills.evidenceRequired']);
      return;
    }
    if (this.tillFields.context.enabled())
      Object.assign(payload, { operationKey: this.tillIntentId });
    this.salesFacade.recordSaleReturn(sale.saleId, payload);
  }

  getDraft(saleItemId: string): ReturnLineDraft | null {
    return this.returnDrafts().find((draft) => draft.saleItemId === saleItemId) ?? null;
  }

  isFullyReturned(item: SaleItemDto): boolean {
    return item.returnableQuantity <= 0;
  }

  getMaxRefundAmount(item: SaleItemDto, quantity: number): number {
    const grossOriginalValue = quantity * item.salesPrice;
    if (item.taxRatePercent <= 0 || item.isPriceIncludingTax) {
      return this.roundMoney(grossOriginalValue);
    }

    return this.roundMoney(grossOriginalValue + (grossOriginalValue * item.taxRatePercent) / 100);
  }

  getPreviewItemName(saleItemId: string): string {
    return (
      this.saleInput()?.items.find((line) => line.saleItemId === saleItemId)?.itemName ||
      this.transloco.translate('sales.detail.unknownItem')
    );
  }

  getPreviewLineRefundAmount(saleItemId: string): number | null {
    const line = this.returnPreview()?.lines.find(
      (previewLine) => previewLine.saleItemId === saleItemId,
    );
    return line?.financial?.approvedRefundAmount ?? null;
  }

  isServiceLine(item: SaleItemDto): boolean {
    return item.lineType === 'Service';
  }

  customerName(): string {
    return (
      this.saleInput()?.customerName || this.transloco.translate('sales.invoice.walkInCustomer')
    );
  }

  lineTypeLabel(item: SaleItemDto): string {
    return this.transloco.translate(
      item.lineType === 'Service' ? 'sales.newSale.servicesSection' : 'sales.newSale.goodsSection',
    );
  }

  returnLineHint(item: SaleItemDto): string {
    if (this.isServiceLine(item)) {
      return this.transloco.translate('sales.returns.preview.managerApprovalRequired');
    }

    return this.transloco.translate(
      item.returnableQuantity > 0
        ? 'sales.returns.preview.returnable'
        : 'sales.returns.preview.fullyReturned',
    );
  }

  /**
   * Decimals a returned quantity may carry: the item's precision, or that of the sold quantity when a legacy line
   * was sold with more (the server applies the same rule).
   */
  returnScale(item: SaleItemDto): number {
    return Math.max(item.quantityScale, quantityScaleOf(item.quantity));
  }

  returnStep(item: SaleItemDto): number {
    return quantityStep(this.returnScale(item));
  }

  isReturnQuantityTooPrecise(item: SaleItemDto): boolean {
    const quantity = this.getDraft(item.saleItemId)?.quantity ?? 0;
    return !fitsQuantityScale(quantity, this.returnScale(item));
  }

  tooPreciseMessage(item: SaleItemDto): string {
    const scale = this.returnScale(item);
    const unit =
      item.uom?.trim() || this.transloco.translate('sales.returns.preview.validation.unitFallback');
    return scale === 0
      ? this.transloco.translate('sales.returns.preview.validation.tooPreciseWhole', {
          itemName: item.itemName,
          unit,
        })
      : this.transloco.translate('sales.returns.preview.validation.tooPreciseDecimals', {
          itemName: item.itemName,
          unit,
          decimals: scale,
        });
  }

  getReturnableLineCount(): number {
    return this.returnableItems().length;
  }

  getLineConditionPlaceholder(item: SaleItemDto): string {
    return this.transloco.translate(
      this.isServiceLine(item)
        ? 'sales.returns.preview.refundOnlyService'
        : 'sales.returns.preview.required',
    );
  }

  decreaseReturnQuantity(item: SaleItemDto): void {
    const draft = this.getDraft(item.saleItemId);
    this.stepReturnQuantity(item, draft?.quantity ?? 0, -1);
  }

  increaseReturnQuantity(item: SaleItemDto): void {
    const draft = this.getDraft(item.saleItemId);
    this.stepReturnQuantity(item, draft?.quantity ?? 0, 1);
  }

  private stepReturnQuantity(item: SaleItemDto, current: number, direction: 1 | -1): void {
    if (!fitsQuantityScale(current, this.returnScale(item))) {
      return; // a too-precise typed value is corrected by the person, not rounded by a button
    }

    const scale = this.returnScale(item);
    this.updateReturnQuantity(item, normalizeQuantity(current + direction, scale));
  }

  getSelectedStatusLabel(): string {
    return this.transloco.translate('sales.returns.preview.selectedStatus', {
      selected: this.selectedLineCount(),
      total: this.getReturnableLineCount(),
    });
  }

  getPolicyInventoryLine(): string {
    const firstGoods = this.returnableItems().find((item) => item.lineType === 'Goods');
    const itemName =
      firstGoods?.itemName ?? this.transloco.translate('sales.returns.preview.returnableGoods');
    return this.transloco.translate('sales.returns.preview.policyInventoryLine', { itemName });
  }

  getPolicyFinanceLine(): string {
    return this.transloco.translate('sales.returns.preview.policyFinanceLine');
  }

  getPolicyReceiptLine(): string {
    return this.transloco.translate('sales.returns.preview.policyReceiptLine');
  }

  getFooterNote(): string {
    return this.transloco.translate('sales.returns.preview.footerNote');
  }

  private getTaxReversalAmount(item: SaleItemDto, quantity: number): number {
    if (item.taxRatePercent <= 0 || quantity <= 0) {
      return 0;
    }

    const grossOriginalValue = quantity * item.salesPrice;
    const taxAmount = item.isPriceIncludingTax
      ? (grossOriginalValue * item.taxRatePercent) / (100 + item.taxRatePercent)
      : (grossOriginalValue * item.taxRatePercent) / 100;

    return this.roundMoney(taxAmount);
  }

  private getRecordedCreditNoteSummary(): SaleReturnCreditNoteSummaryDto | null {
    const sale = this.salesFacade.selectedSale() ?? this.saleInput();
    const submittedReturnIds = new Set(this.submittedReturnIds());
    const latestReturn = sale?.returns
      ?.filter(
        (saleReturn) =>
          !saleReturn.isVoided &&
          saleReturn.creditNote &&
          !submittedReturnIds.has(saleReturn.saleReturnId),
      )
      .slice()
      .sort(
        (left, right) => new Date(right.returnedAt).getTime() - new Date(left.returnedAt).getTime(),
      )[0];

    return latestReturn?.creditNote ?? null;
  }

  private getCreditNotePrintUrl(code: string): string {
    return `/sales/credit-notes/${encodeURIComponent(code)}/print`;
  }

  private initializeDrafts(): void {
    const sale = this.saleInput();
    if (!sale) return;

    this.returnDrafts.set(
      sale.items.map((item) => ({
        saleItemId: item.saleItemId,
        selected: false,
        quantity: 0,
        condition: null,
        approvedRefundAmount: null,
        notes: '',
      })),
    );

    this.validationMessages.set([]);
    this.dueReductionOverrideAmount.set(null);
    this.dueOverrideReason.set('');
    this.dueOverrideConfirmed.set(false);
    this.payoutDestination.set(null);
    this.creditNoteExpiryMode.set('NoExpiry');
    this.creditNoteExpiryDate.set(null);
    this.clearEditablePreview();
  }

  private updateDraft(
    saleItemId: string,
    update: (draft: ReturnLineDraft) => ReturnLineDraft,
  ): void {
    this.returnDrafts.update((drafts) =>
      drafts.map((draft) => (draft.saleItemId === saleItemId ? update(draft) : draft)),
    );
  }

  private validateReturnDrafts(): string[] {
    const sale = this.saleInput();
    const selectedDrafts = this.selectedDrafts();
    const errors: string[] = [];

    if (!sale || selectedDrafts.length === 0) {
      return [this.transloco.translate('sales.returns.preview.validation.selectLine')];
    }

    for (const draft of selectedDrafts) {
      const item = sale.items.find((line) => line.saleItemId === draft.saleItemId);
      const itemName =
        item?.itemName ?? this.transloco.translate('sales.returns.preview.validation.selectedItem');

      if (!item) {
        errors.push(
          this.transloco.translate('sales.returns.preview.validation.itemUnavailable', {
            itemName,
          }),
        );
        continue;
      }

      if (draft.quantity <= 0) {
        errors.push(
          this.transloco.translate('sales.returns.preview.validation.quantityRequired', {
            itemName,
          }),
        );
      }

      if (!fitsQuantityScale(draft.quantity, this.returnScale(item))) {
        errors.push(this.tooPreciseMessage(item));
      }

      if (draft.quantity > item.returnableQuantity) {
        errors.push(
          this.transloco.translate('sales.returns.preview.validation.quantityExceeded', {
            itemName,
          }),
        );
      }

      if (!draft.condition && item.lineType !== 'Service') {
        errors.push(
          this.transloco.translate('sales.returns.preview.validation.conditionRequired', {
            itemName,
          }),
        );
      }

      if (this.hasFinancialAccess() && draft.approvedRefundAmount === null) {
        errors.push(
          this.transloco.translate('sales.returns.preview.validation.refundRequired', { itemName }),
        );
      }
    }

    return errors;
  }

  private validateSubmit(): string[] {
    const errors = this.validateReturnDrafts();

    if (!this.canSubmitReturns()) {
      errors.push(this.transloco.translate('sales.returns.preview.validation.permissionDenied'));
    }

    if (this.dueReductionOverrideAmount() !== null && !this.dueOverrideConfirmed()) {
      errors.push(this.transloco.translate('sales.returns.preview.validation.confirmDueOverride'));
    }

    const payoutAmount = this.returnPreview()?.financial?.payoutAmount ?? 0;
    if (payoutAmount > 0 && !this.payoutDestination()) {
      errors.push(this.transloco.translate('sales.returns.preview.validation.payoutRequired'));
    }

    const isCreditNote =
      this.mapSelectedPayoutDestination(this.payoutDestination()) ===
      ReturnPayoutDestination.CreditNote;
    if (isCreditNote && this.creditNoteExpiryMode() === 'Custom') {
      const dateStr = this.creditNoteExpiryDate();
      if (!dateStr) {
        errors.push(this.transloco.translate('sales.returns.preview.validation.expiryRequired'));
      } else {
        const selectedDate = new Date(`${dateStr}T00:00:00Z`);
        const today = new Date();
        today.setUTCHours(0, 0, 0, 0);
        if (selectedDate < today) {
          errors.push(this.transloco.translate('sales.returns.preview.validation.expiryPast'));
        }
      }
    }

    return errors;
  }

  private mapSelectedPayoutDestination(destination: number | null): ReturnPayoutDestination | null {
    return mapPayoutDestinationSelectionToReturnPayoutDestination(destination);
  }

  private clampNumber(value: number, min: number, max: number): number {
    if (!Number.isFinite(value)) return min;
    return Math.min(max, Math.max(min, value));
  }

  private normalizeOptional(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  private roundMoney(value: number): number {
    return Math.round(value * 100) / 100;
  }

  private getLineType(saleItemId: string): 'Goods' | 'Service' {
    return (
      this.saleInput()?.items.find((line) => line.saleItemId === saleItemId)?.lineType ?? 'Goods'
    );
  }

  private getRequestedCondition(
    saleItemId: string,
    condition: SaleReturnCondition | null,
  ): SaleReturnCondition | null {
    return this.getLineType(saleItemId) === 'Service' ? null : (condition ?? 1);
  }

  private computeCreditNoteExpiresAt(): string | null {
    const mode = this.creditNoteExpiryMode();
    if (mode === 'NoExpiry') return null;

    const today = new Date();
    let expiryDate: Date;

    if (mode === 'Custom') {
      const dateStr = this.creditNoteExpiryDate();
      if (!dateStr) return null;
      expiryDate = new Date(`${dateStr}T23:59:59Z`);
    } else {
      const days = mode === '30Days' ? 30 : mode === '60Days' ? 60 : 90;
      expiryDate = new Date(today);
      expiryDate.setDate(expiryDate.getDate() + days);
    }

    return expiryDate.toISOString();
  }
}
