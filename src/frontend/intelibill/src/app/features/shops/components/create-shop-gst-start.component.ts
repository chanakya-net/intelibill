import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';

import { GstRegistrationStartComponent } from '../../../shared/gst/gst-registration-start.component';
import type { GstSetupChoice } from '../../../shared/gst/gst-registration-lookup.models';
import { ShopService } from '../services/shop.service';

@Component({
  selector: 'app-create-shop-gst-start',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [GstRegistrationStartComponent],
  template: `
    <app-gst-registration-start
      [initialGstin]="initialGstin()"
      [blocked]="blocked()"
      [lookupRegistration]="lookupRegistration"
      (completed)="completed.emit($event)"
    />
  `,
  host: { class: 'flex flex-1 min-w-0 flex-col' },
})
export class CreateShopGstStartComponent {
  private readonly shopService = inject(ShopService);

  readonly initialGstin = input('');
  readonly blocked = input(false);
  readonly completed = output<GstSetupChoice>();
  readonly lookupRegistration = (gstin: string) => this.shopService.lookupGstRegistration(gstin);
}
