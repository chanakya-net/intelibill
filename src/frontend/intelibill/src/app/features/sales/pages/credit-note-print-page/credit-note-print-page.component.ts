import { closePrintView, injectScopedPrint } from '../../../../core/context/scoped-print';
import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePrinter, LucideX } from '@lucide/angular';
import { forkJoin } from 'rxjs';

import { AuthService } from '../../../../core/auth/auth.service';
import { type ShopDetails, ShopService } from '../../../shops/services/shop.service';
import type { CreditNotePrintDto } from '../../services/sale.models';
import { SaleService } from '../../services/sale.service';
import { UiKitStylesComponent } from '../../../../shared/styles/ui-kit/ui-kit-styles.component';

@Component({
  selector: 'app-credit-note-print-page',
  standalone: true,
  imports: [
    CommonModule,
    TranslocoPipe,
    IbButtonDirective,
    LucidePrinter,
    LucideX,
    UiKitStylesComponent,
  ],
  templateUrl: './credit-note-print-page.component.html',
  styleUrl: './credit-note-print-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreditNotePrintPageComponent {
  private readonly print = injectScopedPrint();
  private readonly route = inject(ActivatedRoute);
  private readonly saleService = inject(SaleService);
  private readonly shopService = inject(ShopService);
  private readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly isLoading = signal(false);
  readonly errorMessage = signal('');
  readonly creditNote = signal<CreditNotePrintDto | null>(null);
  readonly shop = signal<ShopDetails | null>(null);

  constructor() {
    this.loadCreditNote();
  }

  onPrintAgain(): void {
    this.print();
  }

  onClose(): void {
    closePrintView('/sales/credit-notes');
  }

  isExpired(creditNote: CreditNotePrintDto): boolean {
    return creditNote.status === 'Expired';
  }

  isVoided(creditNote: CreditNotePrintDto): boolean {
    return creditNote.status === 'Voided';
  }

  statusKey(creditNote: CreditNotePrintDto): string {
    return `sales.creditNotes.print.status.${creditNote.status}`;
  }

  private loadCreditNote(): void {
    const code = this.route.snapshot.paramMap.get('code');
    const activeShopId = this.authService.session()?.activeShopId;

    if (!code) {
      this.errorMessage.set('sales.creditNotes.print.errors.notFound');
      return;
    }

    if (!activeShopId) {
      this.errorMessage.set('sales.invoice.errors.activeShopNotFound');
      return;
    }

    this.isLoading.set(true);
    this.errorMessage.set('');

    forkJoin({
      creditNote: this.saleService.getCreditNotePrintByCode(code),
      shop: this.shopService.getShopDetails(activeShopId),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
      next: ({ creditNote, shop }) => {
        this.creditNote.set(creditNote);
        this.shop.set(shop);
        this.isLoading.set(false);
        setTimeout(() => this.print());
      },
      error: (error) => {
        this.errorMessage.set(error.error?.detail || 'sales.creditNotes.print.errors.loadFailed');
        this.isLoading.set(false);
      },
    });
  }
}
