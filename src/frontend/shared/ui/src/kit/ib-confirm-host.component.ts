import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { IbButtonDirective } from './ib-button.directive';
import { IbConfirmService } from './ib-confirm-dialog.service';
import { IbDialogComponent } from './ib-dialog.component';

@Component({
  selector: 'ib-confirm-host',
  standalone: true,
  imports: [IbButtonDirective, IbDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-confirm-host.component.html',
})
export class IbConfirmHostComponent {
  protected readonly confirmService = inject(IbConfirmService);
}
