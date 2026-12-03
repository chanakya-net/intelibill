import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { LucideMonitor, LucideMoon, LucideSun } from '@lucide/angular';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';

import {
  IB_PALETTES,
  IbThemeService,
  type IbPaletteId,
  type IbThemePreference,
} from '../theme/ib-theme.service';
import { IbSegmentedControlComponent, type IbSegmentedOption } from './ib-segmented-control.component';
import { IbSelectComponent, type IbSelectOption } from './ib-select.component';

let nextThemeToggleId = 0;

@Component({
  selector: 'ib-theme-toggle',
  standalone: true,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    IbSegmentedControlComponent,
    IbSelectComponent,
    LucideMonitor,
    LucideMoon,
    LucideSun,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-theme-toggle.component.html',
  styleUrl: './ib-theme-toggle.component.css',
  host: {
    '[class.is-inline]': "mode() === 'segmented'",
  },
})
export class IbThemeToggleComponent {
  protected readonly theme = inject(IbThemeService);
  protected readonly selectTriggerId = `ib-theme-palette-select-${++nextThemeToggleId}`;
  protected readonly popoverOpen = signal(false);

  readonly mode = input<'segmented' | 'cycle'>('cycle');
  readonly ariaLabel = input('');
  readonly lightLabel = input('');
  readonly darkLabel = input('');
  readonly systemLabel = input('');
  readonly appearanceLabel = input('');
  readonly paletteLabel = input('');
  readonly modeLabel = input('');
  readonly align = input<'start' | 'center' | 'end'>('end');

  protected readonly paletteOptions: readonly IbSelectOption<IbPaletteId>[] = IB_PALETTES.map(
    (entry) => ({
      value: entry.id,
      label: entry.name,
    }),
  );

  readonly options = computed<readonly IbSegmentedOption<IbThemePreference>[]>(() => [
    { value: 'light', label: this.lightLabel(), icon: LucideSun.icon },
    { value: 'dark', label: this.darkLabel(), icon: LucideMoon.icon },
    { value: 'system', label: this.systemLabel(), icon: LucideMonitor.icon },
  ]);

  readonly showPalettePicker = computed(
    () => this.theme.paletteEnabled && this.paletteLabel().trim().length > 0,
  );

  readonly selectedPaletteName = computed(() => {
    const active = this.theme.palette();
    return IB_PALETTES.find((entry) => entry.id === active)?.name ?? IB_PALETTES[0].name;
  });

  readonly resolvedAppearanceLabel = computed(() => this.appearanceLabel() || this.ariaLabel());

  readonly resolvedModeLabel = computed(() => this.modeLabel() || this.ariaLabel());

  readonly paletteSelectAriaLabel = computed(() => {
    const label = this.paletteLabel();
    const active = this.selectedPaletteName();
    return label && active ? `${label}: ${active}` : label || active;
  });

  readonly cycleAriaLabel = computed(() => {
    const pref = this.theme.preference();
    const activeLabel =
      pref === 'light'
        ? this.lightLabel()
        : pref === 'dark'
          ? this.darkLabel()
          : this.systemLabel();
    const base = this.ariaLabel();
    return base && activeLabel ? `${base}: ${activeLabel}` : base || activeLabel;
  });

  onPopoverStateChanged(state: 'open' | 'closed'): void {
    const open = state === 'open';
    if (this.popoverOpen() !== open) {
      this.popoverOpen.set(open);
    }
  }

  onPopoverClosed(): void {
    if (this.popoverOpen()) {
      this.popoverOpen.set(false);
    }
  }
}
