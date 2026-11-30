import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { AuthService } from '../../../core/auth/auth.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import { BillingMembersService, type BillingMember } from './billing-members.service';

@Component({
  selector: 'app-billing-member-name',
  imports: [IbButtonDirective, TranslocoPipe],
  template: `
    <form class="billing-form-stack" data-testid="billing-member-name" (submit)="save($event, name.value)">
      <div class="ib-field">
        <label for="own-billing-name">{{ 'billing.labels.memberName' | transloco }}</label>
        <input class="ib-input" id="own-billing-name" #name maxlength="80" autocomplete="off"
          [value]="member().displayName ?? ''" [disabled]="busy() || disabled()" />
      </div>
      <button ibButton variant="secondary" size="sm" type="submit" [disabled]="busy() || disabled()">
        {{ 'billing.labels.saveMemberName' | transloco }}
      </button>
      @if (error()) { <p role="alert" class="billing-muted">{{ 'billing.unavailable' | transloco }}</p> }
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingMemberNameComponent {
  readonly member = input.required<BillingMember>();
  readonly account = input.required<string>();
  readonly disabled = input(false);
  readonly saved = output<void>();
  private readonly api = inject(BillingMembersService);
  private readonly auth = inject(AuthService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly untilDestroyed = takeUntilDestroyed<BillingMember>();
  private readonly user = computed(() => this.auth.session()?.user.id);
  protected readonly busy = signal(false);
  protected readonly error = signal(false);

  protected save(event: Event, inputName: string): void {
    event.preventDefault();
    const member = this.member();
    if (this.disabled() || this.busy() || !member.isCurrent) return;
    const user = this.user();
    const account = this.account();
    if (!user || !account) return;
    const name = inputName.trim().normalize('NFC');
    if (name === (member.displayName ?? '') || name.length > 80) return;

    this.busy.set(true);
    this.error.set(false);
    const current = () => user === this.user() && account === this.account() && member.memberId === this.member().memberId;
    this.api.editName(account, name || null).pipe(this.untilDestroyed).subscribe({
      next: result => {
        if (!current()) return;
        this.busy.set(false);
        if (result.memberId === member.memberId) this.saved.emit();
      },
      error: failure => {
        if (!current()) return;
        this.busy.set(false);
        if (!this.authority.deny(user, account, failure)) this.error.set(true);
      },
    });
  }
}
