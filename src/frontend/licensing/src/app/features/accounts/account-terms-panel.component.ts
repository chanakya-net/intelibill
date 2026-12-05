import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  type AccountStatus,
  type ProviderClosure,
  basisLabels,
  formatIstExact,
  stateLabels,
} from './account-status-api.service';
import { AccountCancellationDetailComponent } from './account-cancellation-detail.component';

/**
 * Presentational panel for Tab 1 (Status & Shops) inside the Accounts Split Master-Detail workbench.
 */
@Component({
  selector: 'adm-account-terms-panel',
  imports: [
    RouterLink,
    IbButtonDirective,
    ZonedInstantComponent,
    TranslocoPipe,
    AccountCancellationDetailComponent,
  ],
  templateUrl: './account-terms-panel.component.html',
  styleUrl: './account-status-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountTermsPanelComponent {
  private readonly transloco = inject(TranslocoService);

  readonly account = input.required<string>();
  readonly status = input<AccountStatus | null>(null);
  readonly closures = input<readonly ProviderClosure[] | null>(null);
  readonly closureUnavailable = input(false);
  readonly focusedTerm = input<string | null>(null);
  readonly mayGrant = input(false);
  readonly language = input.required<string>();
  readonly openShopTimeline = output<string>();

  protected readonly hasSynchronization = computed(() =>
    this.status()?.items.some((item) => item.coveredShops.some((shop) => shop.synchronization)) ?? false,
  );
  protected readonly uniqueShopCount = computed(() => {
    const ids = new Set(
      (this.status()?.items ?? []).flatMap((item) => item.coveredShops.map((shop) => shop.shopId)),
    );
    return ids.size;
  });
  protected readonly syncSummaryKey = computed(() => {
    const current = this.status();
    if (!current || !this.hasSynchronization()) {
      return 'resolution.account.inspector.syncUnavailable';
    }
    const allApplied = current.items.every((item) =>
      item.coveredShops.every((shop) => !shop.synchronization || shop.synchronization.state === 'Applied'),
    );
    return allApplied
      ? 'resolution.account.inspector.syncConfirmed'
      : 'resolution.account.inspector.syncPending';
  });
  protected readonly enforcedSummaryKey = computed(() => {
    const current = this.status();
    if (!current) {
      return 'resolution.account.observeOnly';
    }
    const enforced =
      current.observeOnly === false ||
      current.items.some((item) => item.coveredShops.some((shop) => !!shop.synchronization?.enforcementActivatedAt));
    return enforced ? 'resolution.account.enforced' : 'resolution.account.observeOnly';
  });

  protected syncRevisions(accountRev: number | null, shopRev: number | null): string {
    this.language();
    if (shopRev === null) {
      return this.transloco.translate('resolution.account.inspector.syncNotConfirmed');
    }
    return this.transloco.translate('resolution.account.inspector.syncSavedRevisions', {
      account: accountRev,
      shop: shopRev,
    });
  }

  protected exact(value: string | null): string | null {
    return formatIstExact(value, this.language());
  }

  protected rupees(paise: number | null): string {
    this.language();
    return paise === null
      ? this.transloco.translate('resolution.account.notRecorded')
      : new Intl.NumberFormat(this.language(), { style: 'currency', currency: 'INR' }).format(paise / 100);
  }

  protected stateLabel(state: string): string {
    return this.translateFallback(`resolution.account.states.${state}`, stateLabels[state] ?? state);
  }

  protected basisLabel(basis: string): string {
    return this.translateFallback(`resolution.account.bases.${basis}`, basisLabels[basis] ?? basis);
  }

  protected syncStateLabel(state: string): string {
    const fallback: Record<string, string> = {
      Pending: 'Saved, waiting for confirmation',
      Applied: 'Applied',
      NeedsReview: 'Needs review',
    };
    return this.translateFallback(`resolution.account.syncStates.${state}`, fallback[state] ?? state);
  }

  protected deliveryLabel(delivery: string): string {
    const fallback: Record<string, string> = {
      Queued: 'Queued',
      Retrying: 'Retrying',
      AwaitingAcknowledgement: 'Awaiting acknowledgement',
      Acknowledged: 'Acknowledged',
      DeadLetter: 'Delivery attempts exhausted',
    };
    return this.translateFallback(`resolution.account.deliveries.${delivery}`, fallback[delivery] ?? delivery);
  }

  protected closureStateLabel(state: string): string {
    const normalized = state === 'Acknowledged' ? 'Applied' : state;
    const fallback: Record<string, string> = {
      Superseded: 'Superseded without merchant acknowledgement',
      Pending: 'Pending merchant acknowledgement',
      Applied: 'Acknowledged by merchant service',
      NeedsReview: 'Needs review',
    };
    return this.translateFallback(
      `resolution.account.closureStates.${normalized}`,
      fallback[normalized] ?? normalized,
    );
  }

  private translateFallback(key: string, fallback: string): string {
    this.language();
    const value = this.transloco.translate(key);
    return value === key ? fallback : value;
  }
}
