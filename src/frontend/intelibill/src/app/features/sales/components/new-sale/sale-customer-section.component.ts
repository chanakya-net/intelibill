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
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { customerOptionLabel } from '../../../../shared/models/party-directory.models';

export interface CustomerDto {
  readonly customerId: string;
  readonly name: string;
  readonly phoneNumber: string;
  readonly address?: string | null;
}

export interface CustomerSearchQueryEvent {
  readonly query: string;
}

let customerSectionSequence = 0;

@Component({
  selector: 'app-sale-customer-section',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, IbKbdComponent, ReactiveFormsModule, TranslocoPipe],
  templateUrl: './sale-customer-section.component.html',
  styleUrl: './sale-customer-section.component.scss',
})
export class SaleCustomerSectionComponent implements OnInit {
  private readonly destroyRef = inject(DestroyRef);

  readonly controlPrefix = `sale-customer-${++customerSectionSequence}`;
  readonly listboxId = `${this.controlPrefix}-listbox`;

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

  readonly popupOpen = signal(false);
  readonly activeIndex = signal(-1);

  get isPanelVisible(): boolean {
    return this.popupOpen() && this.customerNameSuggestions.length > 0;
  }

  optionId(index: number): string {
    return `${this.listboxId}-option-${index}`;
  }

  activeOptionId(): string | null {
    const index = this.activeIndex();
    return this.isPanelVisible && index >= 0 && index < this.customerNameSuggestions.length
      ? this.optionId(index)
      : null;
  }

  ngOnInit(): void {
    this.customerNameControl.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        if (!value.trim()) {
          this.popupOpen.set(false);
          this.activeIndex.set(-1);
          this.customerSelected.emit(null);
        }
      });
  }

  onCustomerInput(event: Event): void {
    const query = event.target instanceof HTMLInputElement ? event.target.value : '';
    this.activeIndex.set(-1);
    this.popupOpen.set(query.trim().length > 0);
    this.onCustomerNameSearch({ query });
  }

  onCustomerNameSearch(event: CustomerSearchQueryEvent): void {
    this.searchCustomers.emit(event.query);
  }

  onCustomerKeydown(event: KeyboardEvent): void {
    if (event.key === 'ArrowDown') {
      if (this.customerNameSuggestions.length === 0) {
        return;
      }
      event.preventDefault();
      if (!this.popupOpen()) {
        this.popupOpen.set(true);
        this.activeIndex.set(0);
      } else {
        this.activeIndex.set((this.activeIndex() + 1) % this.customerNameSuggestions.length);
      }
      return;
    }

    if (event.key === 'ArrowUp') {
      if (!this.isPanelVisible) {
        return;
      }
      event.preventDefault();
      const next =
        this.activeIndex() <= 0
          ? this.customerNameSuggestions.length - 1
          : this.activeIndex() - 1;
      this.activeIndex.set(next);
      return;
    }

    if (event.key === 'Escape') {
      if (this.popupOpen()) {
        event.preventDefault();
        this.closePopup();
      }
      return;
    }

    if (event.key === 'Enter' && this.isPanelVisible) {
      const index = this.activeIndex();
      if (index >= 0 && index < this.customerNameSuggestions.length) {
        event.preventDefault();
        this.onCustomerSelect(this.customerNameSuggestions[index]);
      }
    }
  }

  onCustomerBlur(): void {
    this.closePopup();
  }

  onCustomerSelect(value: string): void {
    this.closePopup();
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
    const matched = matches.length === 1 ? (matches[0] ?? null) : null;
    this.customerNameControl.setValue(matched?.name ?? value, { emitEvent: false });
    this.customerSelected.emit(matched);
  }

  private closePopup(): void {
    this.popupOpen.set(false);
    this.activeIndex.set(-1);
  }
}
