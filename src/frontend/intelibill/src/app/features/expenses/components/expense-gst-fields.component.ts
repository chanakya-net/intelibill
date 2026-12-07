import { ChangeDetectionStrategy, Component, Injector, computed, inject, input, output } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { of, startWith, switchMap } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { GST_STATE_OPTIONS, isUnionTerritoryWithoutLegislature } from '../../../shared/gst/gst-state-codes';
import { GST_SUPPLY_CLASSES, type GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { blankExpenseGst, expenseGstAmounts, type ExpenseGstDraft } from '../services/expense-gst.models';
import { ExpenseService } from '../services/expense.service';

const EMPTY_OPTIONS = { suppliers: [], shopState: '' } as const;

@Component({
  selector: 'app-expense-gst-fields',
  imports: [FormsModule, IbErrorBannerComponent, LocaleMoneyPipe, TranslocoPipe],
  templateUrl: './expense-gst-fields.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExpenseGstFieldsComponent {
  readonly value = input.required<ExpenseGstDraft | null>();
  readonly allowed = input.required<boolean>();
  readonly disabled = input(false);
  readonly error = input('');
  readonly changed = output<ExpenseGstDraft | null>();

  private readonly injector = inject(Injector);
  private readonly context = inject(ShopContextService);
  private readonly owner = computed(() => this.value() ? this.context.scope() : null);

  protected readonly standalone = { standalone: true };
  protected readonly states = GST_STATE_OPTIONS;
  protected readonly classes = GST_SUPPLY_CLASSES;
  protected readonly supplierTypes = ['Unregistered', 'Regular', 'Composition'] as const;
  protected readonly eligibility = ['Eligible', 'Ineligible17_5', 'ReversalRule42_43', 'IneligibleOther'] as const;
  protected readonly natures = ['InputServices', 'Inputs', 'CapitalGoods'] as const;
  protected readonly options = toSignal(
    toObservable(this.owner).pipe(
      switchMap((owner) => owner?.shopId
        ? this.injector.get(ExpenseService).gstOptions(owner).pipe(startWith(EMPTY_OPTIONS))
        : of(EMPTY_OPTIONS)),
    ),
    { initialValue: EMPTY_OPTIONS },
  );

  protected readonly amounts = computed(() => {
    const draft = this.value();
    if (!draft) return null;

    const amounts = expenseGstAmounts(draft);
    if (!amounts) return null;

    const supplier = this.options().suppliers.find((item) => item.supplierId === draft.supplierId);
    const source = supplier?.stateCode || supplier?.gstin?.slice(0, 2) ||
      draft.supplierStateCode || draft.supplierGstin?.slice(0, 2);
    const destination = draft.placeOfSupplyStateCode || this.options().shopState;
    const cess = { key: 'cess', value: amounts.cess };
    if (!source || !destination) return { total: amounts.total, heads: [cess] };
    if (source !== destination) return { total: amounts.total, heads: [{ key: 'igst', value: Number(amounts.taxPaise) / 100 }, cess] };
    const sgst = amounts.taxPaise / 2n;
    return {
      total: amounts.total,
      heads: [
        { key: 'cgst', value: Number(amounts.taxPaise - sgst) / 100 },
        { key: isUnionTerritoryWithoutLegislature(destination) ? 'utgst' : 'sgst', value: Number(sgst) / 100 },
        cess,
      ],
    };
  });

  protected toggle(event: Event): void {
    this.changed.emit((event.target as HTMLInputElement).checked ? blankExpenseGst() : null);
  }

  protected update(patch: Partial<ExpenseGstDraft>): void {
    const draft = this.value();
    if (draft) this.changed.emit({ ...draft, ...patch });
  }

  protected supplierTypeChanged(supplierRegistrationType: ExpenseGstDraft['supplierRegistrationType']): void {
    const supplierGstin = supplierRegistrationType === 'Unregistered' ? null : this.value()?.supplierGstin ?? null;
    this.update({ supplierRegistrationType, supplierGstin });
  }

  protected supplierChanged(supplierId: string): void {
    this.update({ supplierId: supplierId || null, supplierStateCode: null, supplierGstin: null, supplierName: null,
      supplierRegistrationType: 'Unregistered' });
  }

  protected supplyClassChanged(supplyClass: GstSupplyClass): void {
    this.update(supplyClass === 'Taxable' ? { supplyClass, ratePercent: null }
      : { supplyClass, ratePercent: 0, cessRatePercent: 0, taxOverride: null });
  }
}
