import { ChangeDetectionStrategy, Component, Input, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { TillContextService } from '../services/till-context.service';
import type { TenderMethod, TillSettlementEvidence } from '../services/till.models';

@Component({
  selector: 'app-till-posting-fields',
  standalone: true,
  imports: [FormsModule, IbErrorBannerComponent, TranslocoPipe],
  templateUrl: './till-posting-fields.component.html',
  styleUrl: './till-posting-fields.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillPostingFieldsComponent {
  readonly context = inject(TillContextService);

  @Input() disabled = false;
  @Input() evidence = false;
  @Input() sale = false;
  @Input() refund = false;
  @Input() direction: 'MoneyPaid' | 'MoneyReceived' = 'MoneyPaid';

  readonly methods: TenderMethod[] = ['Cash', 'Upi', 'Card', 'BankTransfer', 'Cheque'];
  method: TenderMethod | '' = '';
  reference = '';
  reason = '';
  disposition: TillSettlementEvidence['disposition'] | '' = '';
  refundConfirmed = false;

  sessionOnly(): Record<string, unknown> {
    const posting = this.context.posting();
    return posting
      ? { tillOwner: this.context.owner(), till: posting.till }
      : { tillOwner: this.context.owner() };
  }

  refundFields(amount: number, external: boolean): Record<string, unknown> {
    if (!external || amount === 0) {
      return this.sessionOnly();
    }
    const fields = this.fields(amount);
    if (this.context.enabled() && !this.refundConfirmed) {
      throw new Error('tills.evidenceRequired');
    }
    return this.context.enabled()
      ? {
          tillOwner: this.context.owner(),
          till: fields['till'],
          refundTender: fields['tenderLine'],
          refundConfirmed: this.refundConfirmed,
        }
      : { tillOwner: this.context.owner() };
  }

  fields(amount: number): Record<string, unknown> {
    if (this.context.error() || !this.context.capability()) {
      throw new Error('tills.capabilityUnknown');
    }
    if (!this.context.enabled()) {
      return { tillOwner: this.context.owner() };
    }
    if (this.evidence && (!this.disposition || !this.reason.trim())) {
      throw new Error('tills.evidenceRequired');
    }
    if (this.evidence && this.disposition === 'NoPhysicalMovement') {
      return {
        tillOwner: this.context.owner(),
        settlementEvidence: { disposition: this.disposition, reason: this.reason.trim() },
      };
    }
    if (amount <= 0) {
      throw new Error('tills.noMovementRequired');
    }
    // An enabled till must supply a posting or throw the session error.
    // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
    const posting = this.context.posting()!;
    if (!this.method) {
      throw new Error('tills.tenderRequired');
    }
    const tender = {
      method: this.method,
      appliedAmount: amount,
      externalReference: this.reference.trim() || null,
    };
    return this.evidence
      ? {
          tillOwner: this.context.owner(),
          till: posting.till,
          settlementEvidence: { disposition: this.disposition, reason: this.reason.trim(), tender },
        }
      : {
          tillOwner: this.context.owner(),
          till: posting.till,
          tenderLine: tender,
          method: this.method,
          externalReference: tender.externalReference,
        };
  }
}
