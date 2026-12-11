import { CurrencyPipe, DatePipe, KeyValuePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucidePrinter } from '@lucide/angular';

import { injectScopedPrint } from '../../../core/context/scoped-print';
import { tillEvidenceLabel, tillPurposeLabel } from '../services/till-labels';
import type { TillSession } from '../services/till.models';
import { TillService } from '../services/till.service';
import { UiKitStylesComponent } from '../../../shared/styles/ui-kit/ui-kit-styles.component';

@Component({
  selector: 'app-till-close-print-page',
  standalone: true,
  imports: [
    CurrencyPipe,
    DatePipe,
    IbButtonDirective,
    IbErrorBannerComponent,
    KeyValuePipe,
    LucideArrowLeft,
    LucidePrinter,
    RouterLink,
    TranslocoPipe,
    UiKitStylesComponent,
  ],
  templateUrl: './till-close-print-page.component.html',
  styleUrl: './till-close-print-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillClosePrintPageComponent {
  private readonly printCurrent = injectScopedPrint();
  private readonly api = inject(TillService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly purposeLabel = tillPurposeLabel;
  readonly evidenceLabel = tillEvidenceLabel;
  readonly session = signal<TillSession | null>(null);
  readonly error = signal(false);

  constructor() {
    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.api
        .detail(id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (x) => this.session.set(x.session),
          error: () => this.error.set(true),
        });
    }
  }

  print(): void {
    this.printCurrent();
  }
}
