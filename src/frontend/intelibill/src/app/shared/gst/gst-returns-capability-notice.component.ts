import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { ShopPermissionsService } from '../../core/layout/shop-permissions.service';
import { ShopGstCatalogueContextService } from './shop-gst-catalogue-context.service';

@Component({
  selector: 'app-gst-returns-capability-notice',
  standalone: true,
  imports: [TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: '../../core/layout/shell-scope-transition.scss',
  template: `
    @if (visible()) {
      <div role="alert" class="shell-scope-transition">
        {{ 'gstReturns.capabilityUnavailable' | transloco }}
        <button type="button" (click)="context.refresh()">{{ 'gstReturns.overview.retry' | transloco }}</button>
      </div>
    }
  `,
})
export class GstReturnsCapabilityNoticeComponent {
  readonly context = inject(ShopGstCatalogueContextService);
  private readonly permissions = inject(ShopPermissionsService);
  readonly visible = computed(() => this.permissions.isOwnerOrManagerOfActiveShop()
    && this.context.capability().status === 'error');
}
