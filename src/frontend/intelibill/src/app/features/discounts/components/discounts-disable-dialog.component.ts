import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideBan } from '@lucide/angular';

@Component({
  selector: 'app-discounts-disable-dialog',
  standalone: true,
  imports: [FormsModule, IbButtonDirective, IbDialogComponent, IbErrorBannerComponent, LucideBan, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './discounts-disable-dialog.component.html',
  styleUrl: './discounts-disable-dialog.component.scss',
})
export class DiscountsDisableDialogComponent {
  @Input({ required: true }) visible = false;
  @Input() disableSubmitting = false;
  @Input() disableReason = '';
  @Input() errorKey = '';

  @Output() readonly closeRequested = new EventEmitter<void>();
  @Output() readonly disableReasonChange = new EventEmitter<string>();
  @Output() readonly confirm = new EventEmitter<void>();

  onReasonChange(value: string): void {
    this.disableReasonChange.emit(value);
  }

  onCloseRequested(): void {
    if (this.disableSubmitting) {
      return;
    }
    this.closeRequested.emit();
  }

  onDialogHide(): void {
    this.onCloseRequested();
  }

  onConfirm(): void {
    if (this.disableSubmitting) {
      return;
    }
    this.confirm.emit();
  }
}
