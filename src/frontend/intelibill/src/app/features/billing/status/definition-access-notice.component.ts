import { ChangeDetectionStrategy, Component, effect, inject, untracked } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideAlertCircle, LucideRefreshCw } from '@lucide/angular';
import { OperatingAccessHintService } from './operating-access-hint.service';

@Component({
  selector: 'app-definition-access-notice',
  standalone: true,
  imports: [IbButtonDirective, TranslocoPipe, LucideAlertCircle, LucideRefreshCw],
  templateUrl: './definition-access-notice.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DefinitionAccessNoticeComponent {
  readonly access = inject(OperatingAccessHintService);

  constructor() {
    effect(() => {
      if (this.access.scope()?.shopId) {
        untracked(() => void this.access.refresh());
      }
    });
  }
}
