import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input, LOCALE_ID, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import type { SaleCancellationDto } from '../services/sale-cancellation.models';

/** A separate commercial reference; the original issued document is never rewritten. */
@Component({
  selector: 'app-sale-cancellation-record',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, TranslocoPipe],
  templateUrl: './sale-cancellation-record.component.html',
  styleUrl: './sale-cancellation-record.component.scss',
})
export class SaleCancellationRecordComponent {
  private readonly locale = inject(LOCALE_ID);
  @Input() cancellation: SaleCancellationDto | null = null;

  cancellationTime(c: SaleCancellationDto): string {
    return new Intl.DateTimeFormat(this.locale, {
      timeZone: c.businessTimeZoneId,
      day: '2-digit',
      month: 'short',
      year: 'numeric',
      hour: 'numeric',
      minute: '2-digit',
      hour12: true,
    }).format(new Date(c.cancelledAt));
  }

  disclaimer(c: SaleCancellationDto): string {
    return (
      'Commercial cancellation record — not a GST credit note.' +
      (c.cashRefundAmount > 0
        ? " Cash refund is recorded from the operator's confirmation."
        : '')
    );
  }
}
