import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  OnInit,
  Output,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { LucidePlus } from '@lucide/angular';

import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import {
  fillFromPickedHsnSuggestion,
  fillUntouchedFromHsnSuggestion,
} from '../../inventory/components/hsn-suggestion-popup/hsn-suggestion-form';
import { HsnSuggestionPopupComponent } from '../../inventory/components/hsn-suggestion-popup/hsn-suggestion-popup.component';
import { HsnSuggestionLookupService } from '../../inventory/services/hsn-suggestion-lookup.service';
import type { HsnSuggestion } from '../../inventory/services/inventory.models';
import { ServiceService } from '../services/service.service';
import { InputValidators } from '../../../shared/forms/input-validation';

@Component({
  selector: 'app-add-service-overlay',
  standalone: true,
  imports: [
    DefinitionAccessNoticeComponent,
    ReactiveFormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucidePlus,
    HsnSuggestionPopupComponent,
    TranslocoPipe,
  ],
  providers: [HsnSuggestionLookupService],
  templateUrl: './add-service-overlay.component.html',
  styleUrl: './add-service-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AddServiceOverlayComponent implements OnInit {
  readonly definitionAccess = inject(OperatingAccessHintService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly serviceService = inject(ServiceService);
  readonly hsnLookup = inject(HsnSuggestionLookupService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly isSubmitting = signal(false);
  readonly serverError = signal('');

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

  onHsnSuggestionPicked(suggestion: HsnSuggestion): void {
    fillFromPickedHsnSuggestion(
      suggestion,
      this.form.controls.hsnCode,
      this.form.controls.taxRatePercent,
    );
  }

  async onSubmit(): Promise<void> {
    if (this.isSubmitting() || this.definitionAccess.blockingMessage()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const scope = this.definitionAccess.scope();
    this.isSubmitting.set(true);
    this.serverError.set('');

    this.serviceService
      .addService({
        name: this.form.controls.name.value.trim(),
        description: this.nullableTrimmed(this.form.controls.description.value),
        price: Number(this.form.controls.price.value),
        hsnCode: this.nullableTrimmed(this.form.controls.hsnCode.value),
        taxRatePercent: Number(this.form.controls.taxRatePercent.value),
        taxIncluded: this.form.controls.taxIncluded.value,
        isActive: true,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.isSubmitting.set(false);
          if (scope !== this.definitionAccess.scope()) {
            return;
          }
          this.saved.emit();
          this.closeRequested.emit();
        },
        error: (error: unknown) => {
          this.serverError.set(
            this.definitionAccess.creationError(error, scope, 'services.saveFailed') ?? '',
          );
          this.isSubmitting.set(false);
        },
      });
  }

  private async lookupHsn(): Promise<void> {
    const only = await this.hsnLookup.lookup(this.form.controls.name.value);
    if (only) {
      fillUntouchedFromHsnSuggestion(
        only,
        this.form.controls.hsnCode,
        this.form.controls.taxRatePercent,
      );
    }
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }
}
