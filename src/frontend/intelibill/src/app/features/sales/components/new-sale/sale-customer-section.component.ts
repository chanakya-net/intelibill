import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  OnInit,
  Output,
  inject,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { AutoCompleteCompleteEvent, AutoCompleteModule } from 'primeng/autocomplete';

import { customerOptionLabel } from '../../../../shared/models/party-directory.models';

export interface CustomerDto {
  readonly customerId: string;
  readonly name: string;
  readonly phoneNumber: string;
  readonly address?: string | null;
}

let customerSectionSequence = 0;

@Component({
  selector: 'app-sale-customer-section',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AutoCompleteModule,
    CommonModule,
    IbKbdComponent,
    ReactiveFormsModule,
    TranslocoPipe,
  ],
  templateUrl: './sale-customer-section.component.html',
  styleUrl: './sale-customer-section.component.scss',
})
export class SaleCustomerSectionComponent implements OnInit {
  private readonly destroyRef = inject(DestroyRef);

  readonly controlPrefix = `sale-customer-${++customerSectionSequence}`;
  @Input() selectedCustomer: CustomerDto | null = null;
  @Input({ required: true }) customerNameControl!: FormControl<string>;
  @Input({ required: true }) customerPhoneControl!: FormControl<string>;
  @Input() customerNameSuggestions: string[] = [];
  @Input() customers: readonly CustomerDto[] = [];
  @Input() isOfflineMode = false;
  @Input() searchLoading = false;
  @Input() searchError = false;

  @Output() customerSelected = new EventEmitter<CustomerDto | null>();
  @Output() searchCustomers = new EventEmitter<string>();

  ngOnInit(): void {
    this.customerNameControl.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        if (!value.trim()) {
          this.customerSelected.emit(null);
        }
      });
  }

  onCustomerNameSearch(event: AutoCompleteCompleteEvent): void {
    this.searchCustomers.emit(event.query);
  }

  onCustomerSelect(value: string): void {
    const normalized = value.trim().toLowerCase();
    if (!normalized) {
      this.customerSelected.emit(null);
      return;
    }

    const matches = this.customers.filter(
      (customer) =>
        customerOptionLabel(customer).toLowerCase() === normalized ||
        customer.name.trim().toLowerCase() === normalized,
    );
    this.customerSelected.emit(matches.length === 1 ? (matches[0] ?? null) : null);
  }
}
