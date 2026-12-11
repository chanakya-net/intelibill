import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { type FormGroup, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';

@Component({
  selector: 'app-bank-account-form',
  standalone: true,
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './bank-account-form.component.html',
  styleUrl: './bank-account-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BankAccountFormComponent {
  @Input({ required: true }) form!: FormGroup;
  @Input() idPrefix = 'bank';

  readonly accountTypeOptions = [
    { labelKey: 'shops.savings', value: 'Savings' },
    { labelKey: 'shops.current', value: 'Current' },
  ];
}
