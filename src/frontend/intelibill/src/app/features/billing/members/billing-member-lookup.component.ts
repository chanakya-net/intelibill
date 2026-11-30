import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { AuthService } from '../../../core/auth/auth.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import { BillingMembersService, billingMemberLabel, type BillingMember } from './billing-members.service';

@Component({
  selector: 'app-billing-member-lookup',
  imports: [IbButtonDirective, TranslocoPipe],
  templateUrl: './billing-member-lookup.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingMemberLookupComponent {
  readonly account = input.required<string>();
  readonly disabled = input(false);
  readonly selected = output<BillingMember>();
  private readonly api = inject(BillingMembersService);
  private readonly auth = inject(AuthService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly untilDestroyed = takeUntilDestroyed<{ readonly member: BillingMember | null }>();
  private readonly user = computed(() => this.auth.session()?.user.id);
  protected readonly result = signal<BillingMember | null>(null);
  protected readonly state = signal<'idle' | 'searching' | 'found' | 'empty' | 'failed'>('idle');
  protected readonly kind = signal<'email' | 'phone'>('email');
  protected readonly label = billingMemberLabel;

  protected find(event: Event, field: HTMLInputElement): void {
    event.preventDefault();
    const user = this.user();
    const account = this.account();
    const recipient = field.value.trim();
    if (!user || !account || !recipient || this.disabled() || this.state() === 'searching') return;

    this.state.set('searching');
    this.result.set(null);
    const current = () => user === this.user() && account === this.account();
    this.api.lookup(account, this.kind(), recipient).pipe(this.untilDestroyed).subscribe({
      next: ({ member }) => {
        if (!current()) return;
        field.value = '';
        this.result.set(member);
        this.state.set(member ? 'found' : 'empty');
      },
      error: failure => {
        if (!current()) return;
        this.state.set(this.authority.deny(user, account, failure) ? 'idle' : 'failed');
      },
    });
  }
}
