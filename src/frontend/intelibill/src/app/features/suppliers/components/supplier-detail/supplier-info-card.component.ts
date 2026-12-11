import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import type { Supplier } from '../../services/supplier.service';

@Component({
  selector: 'app-supplier-info-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, TranslocoPipe, IbTagComponent],
  templateUrl: './supplier-info-card.component.html',
  styleUrl: './supplier-info-card.component.scss',
})
export class SupplierInfoCardComponent {
  @Input({ required: true }) supplier!: Supplier;
}
