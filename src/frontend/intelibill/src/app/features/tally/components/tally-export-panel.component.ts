import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheckCircle2, LucideDownload } from '@lucide/angular';

import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import { TALLY_EXPORT_SCOPES, type TallyBatchRequest, type TallyGeneratedDownload } from '../models/tally.models';

@Component({
  selector: 'app-tally-export-panel',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, IbButtonDirective, LucideCheckCircle2, LucideDownload, TranslocoPipe],
  templateUrl: './tally-export-panel.component.html',
  styleUrl: './tally-panels.scss',
})
export class TallyExportPanelComponent {
  readonly ready = input.required<boolean>();
  readonly busy = input.required<boolean>();
  readonly summary = input<Omit<TallyGeneratedDownload, 'blob'> | null>(null);
  readonly generate = output<TallyBatchRequest>();
  readonly generateWithoutTracking = output<TallyBatchRequest>();
  readonly openingBalances = output<string>();

  private readonly now = new Date();
  protected readonly scopes = TALLY_EXPORT_SCOPES;
  protected readonly today = formatLocalIsoDate(this.now);
  protected readonly from = signal(
    formatLocalIsoDate(new Date(this.now.getFullYear(), this.now.getMonth(), 1)),
  );
  protected readonly to = signal(this.today);
  protected readonly asOf = signal(this.today);
  protected readonly scope = signal<TallyBatchRequest['scope']>('All');
  protected readonly onlyNew = signal(true);

  protected readonly rangeError = computed(() => {
    const from = this.from();
    const to = this.to();
    if (!from || !to) {
      return 'tally.export.datesRequired';
    }
    if (from > to) {
      return 'tally.export.dateOrder';
    }
    if (Date.parse(to) - Date.parse(from) > 366 * 86400000) {
      return 'tally.export.dateLimit';
    }
    return '';
  });

  protected readonly canExport = computed(() => this.ready() && !this.busy() && !this.rangeError());
  protected readonly canOpenBalances = computed(() => this.ready() && !this.busy() && !!this.asOf());
  protected readonly summaryCounts = computed(() => {
    const summary = this.summary();
    return summary
      ? {
          masters: summary.masterCount,
          vouchers: summary.voucherCount,
          alters: summary.alterCount,
          cancels: summary.cancelCount,
        }
      : {};
  });

  protected submit(untracked = false): void {
    if (!this.canExport()) {
      return;
    }
    const request: TallyBatchRequest = {
      from: this.from(),
      to: this.to(),
      scope: this.scope(),
      mode: this.onlyNew() ? 'OnlyNew' : 'Full',
    };
    if (untracked) {
      this.generateWithoutTracking.emit(request);
    } else {
      this.generate.emit(request);
    }
  }

  protected submitOpeningBalances(): void {
    if (this.canOpenBalances()) {
      this.openingBalances.emit(this.asOf());
    }
  }
}
