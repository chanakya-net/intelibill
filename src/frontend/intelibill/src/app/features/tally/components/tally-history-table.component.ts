import {
  type TemplateRef,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  IbButtonDirective,
  IbDataTableComponent,
  IbEmptyStateComponent,
  type IbTableColumn,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideDownload, LucideFileSpreadsheet } from '@lucide/angular';

import type { TallyBatch } from '../models/tally.models';

@Component({
  selector: 'app-tally-history-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    IbButtonDirective,
    IbDataTableComponent,
    IbEmptyStateComponent,
    LucideDownload,
    TranslocoPipe,
  ],
  templateUrl: './tally-history-table.component.html',
  styleUrl: './tally-panels.scss',
})
export class TallyHistoryTableComponent {
  readonly batches = input.required<readonly TallyBatch[]>();
  readonly loading = input.required<boolean>();
  readonly busy = input.required<boolean>();
  readonly hasPrevious = input(false);
  readonly hasNext = input(false);
  readonly previous = output<void>();
  readonly next = output<void>();
  readonly redownload = output<TallyBatch>();

  private readonly transloco = inject(TranslocoService);
  private readonly language = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });
  private readonly file = viewChild<TemplateRef<{ $implicit: TallyBatch; row: TallyBatch }>>(
    'tallyBatchFile',
  );

  protected readonly emptyIcon = LucideFileSpreadsheet.icon;
  protected readonly navigationBusy = computed(() => this.loading() || this.busy());
  protected readonly canGoBack = computed(() => this.hasPrevious() && !this.navigationBusy());
  protected readonly canGoForward = computed(() => this.hasNext() && !this.navigationBusy());

  protected readonly columns = computed<readonly IbTableColumn<TallyBatch>[]>(() => {
    const lang = this.language();
    const title = (key: string) => this.transloco.translate('tally.history.' + key, {}, lang);
    const counts = new Intl.NumberFormat(lang);
    const when = new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' });
    const date = new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeZone: 'UTC' });
    return [
      { id: 'date', header: title('date'), cell: (batch) => when.format(new Date(batch.requestedAt)) },
      { id: 'range', header: title('range'), cell: (batch) => formatRange(batch, date) },
      {
        id: 'scope',
        header: title('scope'),
        cell: (batch) => this.transloco.translate('tally.scopes.' + batch.scope, {}, lang),
      },
      {
        id: 'mode',
        header: title('mode'),
        cell: (batch) => this.transloco.translate('tally.modes.' + batch.mode, {}, lang),
      },
      {
        id: 'masters',
        header: title('masters'),
        align: 'right',
        cell: (batch) => counts.format(batch.masterCount),
      },
      {
        id: 'vouchers',
        header: title('vouchers'),
        align: 'right',
        cell: (batch) => counts.format(batch.voucherCount),
      },
      {
        id: 'alters',
        header: title('alters'),
        align: 'right',
        cell: (batch) => counts.format(batch.alterCount),
      },
      {
        id: 'cancels',
        header: title('cancels'),
        align: 'right',
        cell: (batch) => counts.format(batch.cancelCount),
      },
      { id: 'file', header: title('file'), template: this.file() },
    ];
  });

  protected readonly trackBatch = (batch: TallyBatch): string => batch.id;
}

function formatRange(batch: TallyBatch, format: Intl.DateTimeFormat): string {
  const from = new Date(batch.from);
  const to = new Date(batch.to);
  return batch.from === batch.to ? format.format(from) : format.formatRange(from, to);
}
