import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import { map } from 'rxjs';

import type { BillingAccount } from '../services/billing-account.models';
import { SubscriptionAccountStepComponent } from './subscription-account-step.component';
import { type HubTab, SubscriptionHubStore, parseHubTab } from './subscription-hub.store';
import { SubscriptionPermissionStepComponent } from './subscription-permission-step.component';
import { SubscriptionPlansStepComponent } from './subscription-plans-step.component';
import { SubscriptionStatusStepComponent } from './subscription-status-step.component';

@Component({
  selector: 'app-subscription-hub-page',
  standalone: true,
  providers: [SubscriptionHubStore],
  imports: [
    TranslocoPipe,
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LucideRefreshCw,
    SubscriptionAccountStepComponent,
    SubscriptionPermissionStepComponent,
    SubscriptionPlansStepComponent,
    SubscriptionStatusStepComponent,
  ],
  templateUrl: './subscription-hub-page.component.html',
  styleUrls: ['../_billing-shared.scss', './subscription-hub-page.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:focus)': 'revalidate()',
    '(document:visibilitychange)': 'revalidate()',
  },
})
export class SubscriptionHubPageComponent {
  protected readonly hub = inject(SubscriptionHubStore);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly tabParam = toSignal(
    this.route.queryParamMap.pipe(map((params) => parseHubTab(params.get('tab')))),
    { initialValue: parseHubTab(this.route.snapshot.queryParamMap.get('tab')) },
  );

  constructor() {
    effect(() => {
      const requested = this.tabParam();
      untracked(() => this.hub.applyRequestedTab(requested));
    });

    this.shortcuts.registerMany(
      [
        {
          id: 'subscription-hub-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.transloco.translate('billing.reload'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          run: () => this.hub.reloadAll(),
        },
      ],
      this.destroyRef,
    );
  }

  protected selectTab(tab: HubTab): void {
    if (!this.hub.selectTab(tab)) {
      return;
    }
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  protected onAccountCreated(account: BillingAccount): void {
    this.hub.recordCreatedAccount(account);
    if (this.hub.activeShopId()) {
      this.selectTab('permission');
    }
  }

  protected onShopLinked(): void {
    this.hub.reloadStatus(true);
    this.selectTab('plans');
  }

  protected onPlanActivated(): void {
    this.hub.reloadStatus(true);
    this.selectTab('status');
  }

  protected revalidate(): void {
    this.hub.revalidate();
  }
}
