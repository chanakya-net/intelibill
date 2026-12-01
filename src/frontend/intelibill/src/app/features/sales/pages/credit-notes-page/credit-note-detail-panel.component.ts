import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideBan, LucideX } from '@lucide/angular';

import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import type { CreditNoteDetailDto } from '../../services/sale.models';
import {
  creditNoteStatusKey,
  creditNoteStatusTone,
  formatCreditNoteCurrency,
  formatCreditNoteDateTime,
} from './credit-notes.util';

@Component({
  selector: 'app-credit-note-detail-panel',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbButtonDirective, IbTagComponent, LucideBan, LucideX, PageSkeletonComponent, TranslocoPipe],
  templateUrl: './credit-note-detail-panel.component.html',
  styleUrl: './credit-note-detail-panel.component.scss',
})
export class CreditNoteDetailPanelComponent {
  readonly detail = input<CreditNoteDetailDto | null>(null);
  readonly loading = input(false);
  readonly canVoid = input(false);
  readonly inline = input(false);
  readonly showClose = input(false);

  readonly voidRequested = output<void>();
  readonly closeRequested = output<void>();

  readonly getStatusTone = creditNoteStatusTone;
  readonly getStatusTranslationKey = creditNoteStatusKey;
  readonly formatCurrency = formatCreditNoteCurrency;
  readonly formatDateTime = formatCreditNoteDateTime;
}
