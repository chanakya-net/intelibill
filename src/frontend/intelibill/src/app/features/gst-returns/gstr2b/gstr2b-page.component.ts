import { DatePipe, DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy, Component, DestroyRef, afterRenderEffect, computed, effect, inject, signal, untracked,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import type { SupplierBillListItem } from '@intelibill/api';
import { IbButtonDirective, IbPageHeaderComponent, IbSegmentedControlComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { firstValueFrom, takeUntil } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { Gstr2bBookingHandoff, type Gstr2bBookingPrefill } from '../../../core/services/gstr2b-booking-handoff.service';
import { Gstr2bActionComponent } from './gstr2b-action.component';
import { Gstr2bBills } from './gstr2b-bills.service';
import { Gstr2bDetailComponent } from './gstr2b-detail.component';
import { Gstr2bFacade } from './gstr2b.facade';
import type { CaseActionRequest, CaseDetail } from './gstr2b.models';
import { Gstr2bRecordsComponent } from './gstr2b-records.component';
import { Gstr2bSummaryComponent } from './gstr2b-summary.component';
import { Gstr2bUploadComponent } from './gstr2b-upload.component';

const tabs = ['import', 'summary', 'matches', 'cases'] as const;
type Tab = typeof tabs[number];

@Component({
  selector: 'app-gstr2b-page',
  imports: [
    DatePipe, RouterLink, TranslocoPipe, IbPageHeaderComponent, IbButtonDirective, IbSegmentedControlComponent, Gstr2bUploadComponent,
    Gstr2bSummaryComponent, Gstr2bRecordsComponent, Gstr2bDetailComponent, Gstr2bActionComponent,
  ],
  templateUrl: './gstr2b-page.component.html',
  styleUrl: './gstr2b-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Gstr2bPageComponent {
  private readonly document = inject(DOCUMENT);
  private readonly destroy = inject(DestroyRef);
  private readonly shop = inject(ShopContextService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly bills = inject(Gstr2bBills);
  private readonly booking = inject(Gstr2bBookingHandoff);
  private readonly transloco = inject(TranslocoService);
  private readonly language = toSignal(this.transloco.langChanges$);
  protected readonly facade = inject(Gstr2bFacade);
  private readonly params = toSignal(this.route.queryParamMap);
  private readonly defaultPeriod = previousMonth();
  private readonly requestedPeriod = computed(() => this.params()?.get('period') || this.defaultPeriod);
  private readonly requestedCase = computed(() => this.params()?.get('case') ?? '');
  protected readonly state = this.facade.state;
  protected readonly scopeEpoch = computed(() => this.shop.scope()?.epoch ?? -1);
  protected readonly tabOptions = computed(() => {
    this.language();
    return tabs.map((value) => ({ value, label: this.transloco.translate('gstReturns.gstr2b.tabs.' + value) }));
  });
  protected readonly tab = signal<Tab>('summary');
  private readonly visibleCaseId = computed(() => this.tab() === 'cases' ? this.state().detail.value?.id : undefined);
  protected readonly candidates = signal<readonly SupplierBillListItem[]>([]);
  protected readonly nextBillCursor = signal<string | null>(null);
  protected readonly billsBusy = signal(false);
  protected readonly billsError = signal('');
  protected readonly bookingError = signal('');
  protected readonly bookingBusy = signal(false);
  private caseSelection = 0;
  protected readonly filed = computed(() => this.state().summary.value?.filed === true);
  protected readonly blocked = computed(() => this.filed() || this.shop.dataRestricted()
    || this.state().writeBusy || this.state().summary.busy || !this.state().summary.value);
  protected readonly actionBlocked = computed(() => this.blocked() || this.bookingBusy());
  protected readonly hasMoreBills = computed(() => !!this.nextBillCursor());
  protected readonly bookedBillId = computed(() => {
    const booked = this.booking.booked();
    return booked && booked.caseId === this.state().caseId ? booked.billId : '';
  });

  constructor() {
    const detach = this.shop.onDetach(() => this.resetCaseInputs());
    this.destroy.onDestroy(detach);
    effect(() => {
      const scope = this.shop.scope();
      const period = this.requestedPeriod();
      const caseId = this.requestedCase();
      if (!scope || this.shop.dataRestricted()) return;
      untracked(() => {
        this.facade.selectPeriod(/^\d{4}-(0[1-9]|1[0-2])$/.test(period) ? period : this.defaultPeriod);
        if (caseId) this.tab.set('cases');
        this.facade.selectCase(caseId);
      });
    });
    afterRenderEffect(() => {
      // The case heading is the starting point for keyboard and screen-reader review.
      if (this.visibleCaseId()) {
        this.document.getElementById('gstr2b-case-detail-title')?.focus({ preventScroll: false });
      }
    });
  }

  protected setPeriod(period: string): void {
    if (!period || this.state().writeBusy) return;
    this.resetCaseInputs();
    this.booking.clearBooked();
    void this.router.navigate([], { relativeTo: this.route, queryParams: { period } });
  }

  protected openCase(caseId: string): void {
    this.resetCaseInputs();
    this.facade.selectCase(caseId);
  }

  protected closeCase(): void {
    const caseId = this.state().caseId;
    this.openCase('');
    if (this.requestedCase()) {
      void this.router.navigate([], { relativeTo: this.route, queryParams: { period: this.state().period } });
    }
    this.document.getElementById(`gstr2b-open-case-${caseId}`)?.focus();
  }

  protected async loadBills(more = false): Promise<void> {
    const scope = this.shop.scope();
    const detail = this.state().detail.value;
    const selection = this.caseSelection;
    if (!scope || !detail || this.billsBusy()) return;

    this.billsBusy.set(true);
    this.billsError.set('');
    try {
      const cursor = more ? this.nextBillCursor() : null;
      const page = await firstValueFrom(this.bills.candidates(scope, detail.supplierGstin, cursor).pipe(
        takeUntil(this.shop.changes$),
        takeUntilDestroyed(this.destroy),
      ));
      if (!this.currentCase(scope.epoch, detail.id, selection)) return;
      this.candidates.set(cursor ? [...this.candidates(), ...page.items] : page.items);
      this.nextBillCursor.set(page.nextCursor);
    } catch {
      if (this.currentCase(scope.epoch, detail.id, selection)) this.billsError.set('gstReturns.gstr2b.readFailed');
    } finally {
      if (this.currentCase(scope.epoch, detail.id, selection)) this.billsBusy.set(false);
    }
  }

  protected async bookBill(detail: CaseDetail): Promise<void> {
    const scope = this.shop.scope();
    const document = detail.portal;
    const selection = this.caseSelection;
    if (!scope || this.actionBlocked() || !document || document.kind === 'IsdDocument' || document.kind === 'BillOfEntry') return;
    this.bookingError.set('');
    this.bookingBusy.set(true);
    try {
      const suppliers = await firstValueFrom(this.bills.suppliers(scope).pipe(
        takeUntil(this.shop.changes$),
        takeUntilDestroyed(this.destroy),
      ));
      if (!this.currentCase(scope.epoch, detail.id, selection)) return;
      const supplier = suppliers.find((item) => item.isActive && item.gstin === document.supplierGstin);
      const prefill: Gstr2bBookingPrefill = {
        caseId: detail.id,
        period: detail.period,
        supplierId: supplier?.supplierId ?? '',
        supplierDocumentNumber: document.documentNumber,
        supplierDocumentDate: document.documentDate,
        bookingDate: chooseBookingDate(detail.period, document.documentDate),
        documentType: document.kind,
        placeOfSupplyStateCode: document.placeOfSupplyStateCode,
        reverseCharge: document.reverseCharge,
        documentTotal: document.amounts.documentValue,
      };
      this.booking.start(prefill);
      await this.router.navigate(['/supplier-bills', 'new'], { queryParams: { gstr2bCase: detail.id } });
    } catch {
      if (this.currentCase(scope.epoch, detail.id, selection)) this.bookingError.set('gstReturns.gstr2b.readFailed');
    } finally {
      if (this.currentCase(scope.epoch, detail.id, selection)) this.bookingBusy.set(false);
    }
  }

  protected async submitAction(caseId: string, request: CaseActionRequest): Promise<void> {
    if (await this.facade.caseAction(caseId, request) && request.action === 'BookNewBill') this.booking.clearBooked();
  }

  private currentCase(epoch: number, caseId: string, selection: number): boolean {
    return !this.destroy.destroyed && this.shop.epoch() === epoch && caseId === this.state().caseId
      && this.caseSelection === selection;
  }

  private resetCaseInputs(): void {
    this.caseSelection++;
    this.bookingBusy.set(false);
    this.candidates.set([]);
    this.nextBillCursor.set(null);
    this.billsBusy.set(false);
    this.billsError.set('');
    this.bookingError.set('');
  }
}

function previousMonth(): string {
  const date = new Date();
  date.setDate(1);
  date.setMonth(date.getMonth() - 1);
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}`;
}

function chooseBookingDate(period: string, documentDate: string): string {
  if (documentDate.startsWith(period + '-')) return documentDate;
  const [year, month] = period.split('-').map(Number);
  const endDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
  return `${period}-${String(endDay).padStart(2, '0')}`;
}
