import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePrinter, LucideX } from '@lucide/angular';
import { catchError, combineLatest, map, of, startWith, switchMap } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { closePrintView, injectScopedPrint } from '../../../core/context/scoped-print';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { UiKitStylesComponent } from '../../../shared/styles/ui-kit/ui-kit-styles.component';
import { SupplierReturnService } from '../services/supplier-return.service';

@Component({
  selector: 'app-supplier-return-debit-note-print',
  imports: [
    IbButtonDirective,
    IbErrorBannerComponent,
    LocaleBusinessDatePipe,
    LocaleMoneyPipe,
    LucidePrinter,
    LucideX,
    TranslocoPipe,
    UiKitStylesComponent,
  ],
  templateUrl: './supplier-return-debit-note-print.component.html',
  styleUrl: './supplier-return-debit-note-print.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierReturnDebitNotePrintComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly service = inject(SupplierReturnService);
  private readonly scope = inject(ShopContextService).scope;
  protected readonly print = injectScopedPrint();

  protected readonly state = toSignal(
    combineLatest([toObservable(this.scope), this.route.paramMap]).pipe(
      switchMap(([owner, params]) => {
        const id = params.get('returnId');
        if (!owner?.shopId || !id) return of({ note: null, loading: false });

        return this.service.getDebitNote(owner, id).pipe(
          map((note) => ({ note, loading: false })),
          startWith({ note: null, loading: true }),
          catchError(() => of({ note: null, loading: false })),
        );
      }),
    ),
    { initialValue: { note: null, loading: true } },
  );

  protected close(): void {
    closePrintView('/supplier-returns');
  }
}
