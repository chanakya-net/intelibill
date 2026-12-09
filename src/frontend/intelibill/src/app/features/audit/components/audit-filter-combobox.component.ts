import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronDown } from '@lucide/angular';
import {
  BrnCombobox,
  BrnComboboxAnchor,
  BrnComboboxContent,
  BrnComboboxEmpty,
  BrnComboboxInput,
  BrnComboboxItem,
  BrnComboboxList,
  BrnComboboxPopoverTrigger,
} from '@spartan-ng/brain/combobox';
import { BrnPopover, BrnPopoverContent } from '@spartan-ng/brain/popover';
import type { IbRecordChoice } from '@intelibill/ui';

@Component({
  selector: 'app-audit-filter-combobox',
  imports: [
    BrnCombobox,
    BrnComboboxAnchor,
    BrnComboboxContent,
    BrnComboboxEmpty,
    BrnComboboxInput,
    BrnComboboxItem,
    BrnComboboxList,
    BrnComboboxPopoverTrigger,
    BrnPopover,
    BrnPopoverContent,
    LucideChevronDown,
    TranslocoPipe,
  ],
  templateUrl: './audit-filter-combobox.component.html',
  styleUrl: './audit-filter-combobox.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditFilterComboboxComponent {
  readonly controlId = input.required<string>();
  readonly label = input.required<string>();
  readonly allLabel = input.required<string>();
  readonly options = input.required<readonly IbRecordChoice[]>();
  readonly value = input.required<string>();
  readonly valueChange = output<string>();

  private readonly labelsById = computed(() => new Map(this.options().map(({ id, label }) => [id, label])));
  protected readonly choices = computed(() => [{ id: '', label: this.allLabel() }, ...this.options()]);
  protected readonly displayLabel = (id: string) => id === '' ? this.allLabel() : (this.labelsById().get(id) ?? id);
  protected readonly hasChoice = (id: string | null | undefined) => id != null;
}
