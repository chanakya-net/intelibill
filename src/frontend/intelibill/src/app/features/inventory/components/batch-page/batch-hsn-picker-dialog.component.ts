import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbAutocompleteComponent, IbButtonDirective } from '@intelibill/ui';

import { BatchRowFormStateService } from '../../services/batch-row-form-state.service';

@Component({
  selector: 'app-batch-hsn-picker-dialog',
  standalone: true,
  imports: [FormsModule, IbAutocompleteComponent, IbButtonDirective, TranslocoPipe],
  templateUrl: './batch-hsn-picker-dialog.component.html',
  styleUrl: './batch-hsn-picker-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BatchHsnPickerDialogComponent {
  readonly state = inject(BatchRowFormStateService);

  onHsnInput(event: Event): void {
    const query = (event.target as HTMLInputElement | null)?.value ?? '';
    this.state.filterPickerHsn({ query });
  }

  onTaxInput(event: Event): void {
    const query = (event.target as HTMLInputElement | null)?.value ?? '';
    this.state.filterPickerTax({ query });
  }
}
