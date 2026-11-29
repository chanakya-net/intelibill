import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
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
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { LucideCheck } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { InventoryService } from '../../inventory/services/inventory.service';
import type { Service } from '../services/service.models';
import { ServiceService } from '../services/service.service';
import { InputValidators } from '../../../shared/forms/input-validation';

@Component({
  selector: 'app-edit-service-overlay',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideCheck,
    TranslocoPipe,
  ],
  templateUrl: './edit-service-overlay.component.html',
  styleUrl: './edit-service-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EditServiceOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly serviceService = inject(ServiceService);
  private readonly inventoryService = inject(InventoryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly isSubmitting = signal(false);
  readonly isLoadingHsn = signal(false);
  readonly serverError = signal('');
  readonly suggestedHsnCodes = signal<string[]>([]);
  readonly suggestedTaxSlabs = signal<string[]>([]);

  @Input({ required: true }) service!: Service;
  @Output() readonly closeRequested = new EventEmitter<void>();
  @Output() readonly saved = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group({
    name: ['', InputValidators.requiredText(180)],
    description: ['', InputValidators.optionalText(1000)],
    price: [0, InputValidators.positiveNumber()],
    taxIncluded: [true],
    taxRatePercent: [0, InputValidators.percentage()],
    hsnCode: ['', InputValidators.hsnSacCode()],
  });

  constructor() {
    this.form.events.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.cdr.markForCheck();
    });
  }

  ngOnInit(): void {
    this.serverError.set('');
    this.form.patchValue({
      name: this.service.name,
      description: this.service.description ?? '',
      price: this.service.price,
      taxIncluded: this.service.taxIncluded,
      taxRatePercent: this.service.taxRatePercent,
      hsnCode: this.service.hsnCode ?? '',
    });
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onNameBlur(): void {
    void this.lookupHsn();
  }

  selectSuggestedHsnCode(hsnCode: string): void {
    this.form.controls.hsnCode.setValue(hsnCode);
  }

  selectSuggestedTaxSlab(taxPercentage: string): void {
    const parsedTaxRate = this.parseTaxPercentage(taxPercentage);
    if (parsedTaxRate !== null) {
      this.form.controls.taxRatePercent.setValue(parsedTaxRate);
    }
  }

  async onSubmit(): Promise<void> {
    if (this.isSubmitting()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSubmitting.set(true);
    this.serverError.set('');

    this.serviceService
      .updateService(this.service.serviceId, {
        name: this.form.controls.name.value.trim(),
        description: this.nullableTrimmed(this.form.controls.description.value),
        price: Number(this.form.controls.price.value),
        hsnCode: this.nullableTrimmed(this.form.controls.hsnCode.value),
        taxRatePercent: Number(this.form.controls.taxRatePercent.value),
        taxIncluded: this.form.controls.taxIncluded.value,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saved.emit();
          this.closeRequested.emit();
          this.isSubmitting.set(false);
        },
        error: () => {
          this.serverError.set('services.saveFailed');
          this.isSubmitting.set(false);
        },
      });
  }

  private async lookupHsn(): Promise<void> {
    const productName = this.form.controls.name.value.trim();
    if (productName.length < 3) {
      this.suggestedHsnCodes.set([]);
      this.suggestedTaxSlabs.set([]);
      return;
    }

    this.isLoadingHsn.set(true);
    try {
      const result = await firstValueFrom(this.inventoryService.lookupHsn(productName));
      this.suggestedHsnCodes.set([...result.hsnCodes]);
      this.suggestedTaxSlabs.set(result.taxScenarios.map((scenario) => scenario.taxPercentage));

      const suggestedHsn = result.hsnCodes.length === 1 ? result.hsnCodes[0] : null;
      const suggestedTaxRate =
        result.taxScenarios.length === 1
          ? this.parseTaxPercentage(result.taxScenarios[0].taxPercentage)
          : null;

      if (!this.form.controls.hsnCode.dirty && suggestedHsn) {
        this.form.controls.hsnCode.setValue(suggestedHsn);
      }

      if (!this.form.controls.taxRatePercent.dirty && suggestedTaxRate !== null) {
        this.form.controls.taxRatePercent.setValue(suggestedTaxRate);
      }
    } catch {
      this.suggestedHsnCodes.set([]);
      this.suggestedTaxSlabs.set([]);
    } finally {
      this.isLoadingHsn.set(false);
    }
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  private parseTaxPercentage(value: string): number | null {
    const parsed = Number.parseFloat(value.replace('%', '').trim());
    return Number.isFinite(parsed) ? parsed : null;
  }
}
