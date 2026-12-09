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
      [lookupRegistration]="lookupRegistration"
      (completed)="completed.emit($event)"
    />
  `,
  styles: ':host { display: flex; flex: 1 1 auto; min-width: 0; flex-direction: column; }',
})
export class CreateShopGstStartComponent {
  private readonly shopService = inject(ShopService);

  readonly initialGstin = input('');
  readonly completed = output<GstSetupChoice>();
  readonly lookupRegistration = (gstin: string) => this.shopService.lookupGstRegistration(gstin);
}
