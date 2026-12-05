import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import type { EntitlementSynchronization } from '@intelibill/api';
import { IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { formatBillingInstant } from './subscription-status.models';

@Component({
  selector: 'app-entitlement-synchronization',
  standalone: true,
  imports: [TranslocoPipe, IbTagComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './entitlement-synchronization.component.html',
  styleUrl: '../_billing-shared.scss',
})
export class EntitlementSynchronizationComponent {
  readonly synchronization = input<EntitlementSynchronization | null>(null);
  private readonly localization = inject(LocalizationService);

  protected readonly enforced = computed(() => !!this.synchronization()?.enforcementActivatedAt);
  protected readonly enforcementActivatedAt = computed(() =>
    this.instant(this.synchronization()?.enforcementActivatedAt ?? null),
  );
  protected readonly enforcementLabelKey = computed(() =>
    this.enforced() ? 'billing.status.enforcement.enforced' : 'billing.status.enforcement.observeOnly',
  );

  protected instant(value: string | null) {
    return formatBillingInstant(value, this.localization.currentLanguage(), true);
  }
}
