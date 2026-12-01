import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowRight } from '@lucide/angular';

import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { ShopSubscriptionCueService } from './shop-subscription-cue.service';

@Component({
  selector: 'app-shop-subscription-ribbon',
  standalone: true,
  imports: [RouterLink, TranslocoPipe, LucideArrowRight],
  templateUrl: './shop-subscription-ribbon.component.html',
  styleUrl: './shop-subscription-ribbon.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShopSubscriptionRibbonComponent {
  private readonly cue = inject(ShopSubscriptionCueService);
  private readonly permissions = inject(ShopPermissionsService);

  readonly hiddenOnCurrentRoute = input(false);

  protected readonly cueKind = this.cue.cueKind;
  protected readonly isOwner = this.permissions.isOwnerOfActiveShop;
  protected readonly shopName = computed(() => this.permissions.activeShop()?.shopName ?? '');

  protected readonly visible = computed(
    () => !this.hiddenOnCurrentRoute() && this.cueKind() !== 'none' && !!this.shopName(),
  );

  protected readonly queryParams = computed(() => {
    if (!this.isOwner()) {
      return { tab: 'status' };
    }
    return this.cueKind() === 'expired' ? { tab: 'plans' } : null;
  });

  protected readonly messageKey = computed(() => {
    const expired = this.cueKind() === 'expired';
    if (this.isOwner()) {
      return expired ? 'billing.hub.cue.expiredOwner' : 'billing.hub.cue.inactiveOwner';
    }
    return expired ? 'billing.hub.cue.expiredMember' : 'billing.hub.cue.inactiveMember';
  });

  protected readonly ctaKey = computed(() => {
    if (!this.isOwner()) {
      return 'billing.hub.cue.viewStatus';
    }
    return this.cueKind() === 'expired' ? 'billing.hub.cue.renewCta' : 'billing.hub.cue.setupCta';
  });
}
