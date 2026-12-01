import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal } from '@angular/core';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { formatBillingInstant } from '../status/subscription-status.models';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective } from '@intelibill/ui';
import { AuthService } from '../../../core/auth/auth.service';
import { ClosureApi, type ReopeningCandidate } from './closure-api.service';

@Component({
  selector: 'app-owner-reopening',
  imports: [TranslocoPipe, IbButtonDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (scope(); as current) {
      <section class="ib-panel">
        <h2 class="ib-panel__title">{{ 'recordReferences.consent' | transloco }}</h2>
        <button type="button" ibButton variant="secondary" [disabled]="state().busy" (click)="load(current)">
          {{ 'recordReferences.request' | transloco }}
        </button>
        @if (state().rows; as rows) {
          @for (row of rows; track row.closureId) {
            <p>{{ row.shopName }} · {{ instant(row.closedAt) }} · {{ current.displayName }}</p>
            <button type="button" ibButton [disabled]="state().busy" (click)="confirm(current, row)">
              {{ 'recordReferences.consent' | transloco }}
            </button>
          } @empty { <p role="status">{{ 'common.noResults' | transloco }}</p> }
        }
        @if (state().receipt; as receipt) { <p role="status">{{ receipt }}</p> }
        @if (state().failed) { <p role="alert">{{ 'billing.status.unavailable' | transloco }}</p> }
      </section>
    }
  `,
})
export class OwnerReopeningComponent {
  readonly shop = input.required<string>();
  private readonly localization = inject(LocalizationService);
  protected readonly instant = (timestamp: string) => formatBillingInstant(timestamp, this.localization.currentLanguage(), true);
  private readonly api = inject(ClosureApi);
  private readonly auth = inject(AuthService);
  protected readonly scope = computed(() => {
    const session = this.auth.session();
    const shop = this.shop();
    if (!session || session.activeShopId !== shop || !session.shops.some(row => row.shopId === shop && row.role === 'Owner')) return null;
    return {
      shop,
      actor: session.user.id,
      displayName: [session.user.firstName, session.user.lastName].filter(Boolean).join(' ').trim() || session.user.email || '',
    };
  });
  protected readonly state = linkedSignal(() => {
    this.scope();
    return { busy: false, rows: null as readonly ReopeningCandidate[] | null, failed: false, receipt: '' };
  });
  private readonly retry = linkedSignal(() => ({ scope: this.scope(), keys: new Map<string, string>() }));

  protected async load(scope: NonNullable<ReturnType<typeof this.scope>>): Promise<void> {
    if (this.scope() !== scope || this.state().busy) return;
    this.state.set({ busy: true, rows: null, failed: false, receipt: '' });
    try {
      const rows = await this.api.reopeningCandidates(scope.shop);
      if (this.scope() === scope) this.state.update(state => ({ ...state, rows, busy: false }));
    } catch {
      if (this.scope() === scope) this.state.update(state => ({ ...state, failed: true, busy: false }));
    }
  }

  protected async confirm(scope: NonNullable<ReturnType<typeof this.scope>>, row: ReopeningCandidate): Promise<void> {
    if (this.scope() !== scope || this.state().busy || !scope.displayName || !this.state().rows?.includes(row)) return;
    const keys = this.retry().keys;
    const operationKey = keys.get(row.closureId) ?? crypto.randomUUID();
    keys.set(row.closureId, operationKey);
    this.state.update(state => ({ ...state, busy: true, failed: false }));
    try {
      const receipt = await this.api.requestReopening(scope.shop, row.closureId, operationKey, scope.displayName);
      if (this.scope() === scope) this.state.set({ rows: null, busy: false, failed: false, receipt: receipt.reference });
    } catch {
      if (this.scope() === scope) this.state.update(state => ({ ...state, failed: true, busy: false }));
    }
  }
}
