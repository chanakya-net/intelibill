import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { LucideDownload } from '@lucide/angular';
import { AdminSessionService } from '../auth/admin-session.service';
import { ManualPaymentApi, type ConfirmationReference } from './manual-payment-api.service';

@Component({
  selector: 'adm-payment-confirmations',
  imports: [IbButtonDirective, LucideDownload],
  templateUrl: './payment-confirmations.component.html',
  styleUrl: './payment-confirmations.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PaymentConfirmationsComponent {
  readonly account = input.required<string>();
  readonly order = input.required<string>();
  private readonly api = inject(ManualPaymentApi);
  private readonly session = inject(AdminSessionService);
  private readonly scope = computed(() => ({
    account: this.account(),
    order: this.order(),
    admin: this.session.adminId() ?? '',
    session: this.session.sessionId() ?? '',
  }));
  protected readonly rows = signal<readonly ConfirmationReference[]>([]);
  protected readonly busy = signal(false);
  protected readonly hasMore = signal(false);
  protected readonly error = signal(false);
  private destroyed = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
    });
    effect(() => {
      this.scope();
      this.rows.set([]);
      this.hasMore.set(false);
      this.busy.set(false);
      this.error.set(false);
    });
  }

  protected load(more = false): void {
    void this.run(async (scope) => {
      const prior = more ? this.rows() : [];
      const rows = await this.api.confirmations(scope, scope.session, prior.at(-1)?.confirmationId);
      if (this.destroyed || this.scope() !== scope) return;
      const combined = [...prior, ...rows];
      if (new Set(combined.map((row) => row.confirmationId)).size !== combined.length) {
        throw new Error('Repeated confirmation page');
      }
      this.rows.set(combined);
      this.hasMore.set(rows.length === 25);
    });
  }

  protected download(row: ConfirmationReference): void {
    void this.run(async (scope) => {
      const blob = await this.api.confirmationDocument(scope, scope.session, row.confirmationId);
      if (this.destroyed || this.scope() !== scope) return;
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `payment-confirmation-${row.confirmationId}.txt`;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
  }

  private async run(
    work: (scope: { account: string; order: string; admin: string; session: string }) => Promise<void>,
  ): Promise<void> {
    const scope = this.scope();
    if (!scope.admin || !scope.session || !this.session.capabilities().includes('billing') || this.busy()) return;
    this.busy.set(true);
    this.error.set(false);
    try {
      await work(scope);
    } catch {
      if (!this.destroyed && this.scope() === scope) this.error.set(true);
    } finally {
      if (!this.destroyed && this.scope() === scope) this.busy.set(false);
    }
  }
}
