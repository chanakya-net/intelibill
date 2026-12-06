import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  Injector,
  afterNextRender,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePrinter, LucideX } from '@lucide/angular';

import { closePrintView, injectScopedPrint } from '../../../../core/context/scoped-print';
import {
  ApiErrorMessageService,
  type LocalizedError,
} from '../../../../core/i18n/api-error-message.service';
import { UiKitStylesComponent } from '../../../../shared/styles/ui-kit/ui-kit-styles.component';
import { CreditNoteA4Component } from '../../components/credit-note-a4.component';
import type { GstCreditNoteDocumentDto } from '../../services/sale.models';
import { SaleService } from '../../services/sale.service';

@Component({
  selector: 'app-credit-note-document-print-page',
  standalone: true,
  imports: [
    CreditNoteA4Component,
    IbButtonDirective,
    LucidePrinter,
    LucideX,
    TranslocoPipe,
    UiKitStylesComponent,
  ],
  templateUrl: './credit-note-document-print-page.component.html',
  styleUrl: './credit-note-document-print-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreditNoteDocumentPrintPageComponent {
  private readonly print = injectScopedPrint();
  private readonly route = inject(ActivatedRoute);
  private readonly saleService = inject(SaleService);
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  readonly isLoading = signal(false);
  readonly localizedError = signal<LocalizedError | undefined>(undefined);
  readonly errorMessage = signal('');
  readonly creditNote = signal<GstCreditNoteDocumentDto | null>(null);

  constructor() {
    this.loadCreditNote();
  }

  onPrintAgain(): void {
    this.print();
  }

  onClose(): void {
    closePrintView('/sales');
  }

  private loadCreditNote(): void {
    const saleReturnId = this.route.snapshot.paramMap.get('saleReturnId');

    if (!saleReturnId) {
      this.errorMessage.set('apiErrors.gstCreditNoteNotFound');
      return;
    }

    this.isLoading.set(true);
    this.errorMessage.set('');
    this.localizedError.set(undefined);

    this.saleService
      .getSaleReturnCreditNote(saleReturnId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.creditNote.set(response);
          this.isLoading.set(false);
          this.printOnceRendered();
        },
        error: (error) => {
          const localized = this.apiErrors.resolve(error, {
            fallbackKey: 'sales.gstCreditNote.loadFailed',
          });
          this.localizedError.set(localized);
          this.errorMessage.set(localized.messageKey);
          this.isLoading.set(false);
        },
      });
  }

  private printOnceRendered(): void {
    afterNextRender(
      () => {
        void this.printWhenFontsReady();
      },
      { injector: this.injector },
    );
  }

  private async printWhenFontsReady(): Promise<void> {
    const fonts = (document as { fonts?: { ready?: Promise<unknown> } }).fonts;
    await fonts?.ready;
    this.print();
  }
}
