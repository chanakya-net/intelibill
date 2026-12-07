import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { formatLocalIsoDate, nextIsoDate } from '../../../../shared/utils/date-time.util';
import { formatHashPrefix, isValidGstArn } from '../../services/gst-returns.models';

export interface GstReturnFileConfirmPayload {
  readonly arn: string;
  readonly filedOn: string;
}

const ISO_DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/;

@Component({
  selector: 'app-gst-return-file-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    TranslocoPipe,
  ],
  templateUrl: './gst-return-file-dialog.component.html',
  styleUrl: './gst-return-file-dialog.component.scss',
})
export class GstReturnFileDialogComponent {
  readonly open = input(false);
  readonly returnTypeLabel = input('');
  readonly periodLabel = input('');
  readonly preparedHash = input<string | null>(null);
  readonly periodEnd = input<string | null>(null);
  readonly submitting = input(false);
  readonly errorKey = input('');
  readonly external = input(false);

  readonly confirm = output<GstReturnFileConfirmPayload>();
  readonly cancelled = output<void>();

  readonly todayIso = formatLocalIsoDate(new Date());

  readonly arn = linkedSignal<boolean, string>({
    source: this.open,
    computation: () => '',
  });

  readonly filedOn = linkedSignal<boolean, string>({
    source: this.open,
    computation: () => this.todayIso,
  });

  readonly touched = linkedSignal<boolean, boolean>({
    source: this.open,
    computation: () => false,
  });

  /** The server accepts a filing date only after the period has ended. */
  readonly earliestFiledOn = computed(() => {
    const periodEnd = this.periodEnd();
    return periodEnd ? nextIsoDate(periodEnd) : null;
  });

  readonly normalizedArn = computed(() => this.arn().trim().toUpperCase());
  readonly arnValid = computed(() => isValidGstArn(this.normalizedArn()));

  readonly filedOnValid = computed(() => {
    const value = this.filedOn().trim();
    if (!ISO_DATE_PATTERN.test(value)) {
      return false;
    }
    const minDate = this.earliestFiledOn();
    if (minDate && value < minDate) {
      return false;
    }
    return value <= this.todayIso;
  });

  readonly hashPrefix = computed(() => formatHashPrefix(this.preparedHash()));
  readonly showArnError = computed(() => this.touched() && !this.arnValid());
  readonly showFiledOnError = computed(() => this.touched() && !this.filedOnValid());

  readonly canSubmit = computed(
    () =>
      this.arnValid() &&
      this.filedOnValid() &&
      !this.submitting() &&
      Boolean(this.preparedHash()),
  );

  onArnInput(value: string): void {
    this.arn.set(value.toUpperCase());
  }

  onFiledOnInput(value: string): void {
    this.filedOn.set(value);
  }

  onSubmit(): void {
    this.touched.set(true);
    if (!this.canSubmit()) {
      return;
    }
    this.confirm.emit({
      arn: this.normalizedArn(),
      filedOn: this.filedOn().trim(),
    });
  }

  onClose(): void {
    if (!this.submitting()) {
      this.cancelled.emit();
    }
  }
}
