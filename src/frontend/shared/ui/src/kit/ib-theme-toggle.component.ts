import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { LucideMonitor, LucideMoon, LucideSun } from '@lucide/angular';

import { IbThemeService, type IbThemePreference } from '../theme/ib-theme.service';
import { IbSegmentedControlComponent, type IbSegmentedOption } from './ib-segmented-control.component';

@Component({
  selector: 'ib-theme-toggle',
  standalone: true,
  imports: [IbSegmentedControlComponent, LucideMonitor, LucideMoon, LucideSun],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-theme-toggle.component.html',
})
export class IbThemeToggleComponent {
  protected readonly theme = inject(IbThemeService);

  readonly mode = input<'segmented' | 'cycle'>('cycle');
  readonly ariaLabel = input('');
  readonly lightLabel = input('');
  readonly darkLabel = input('');
  readonly systemLabel = input('');

  readonly options = computed<readonly IbSegmentedOption<IbThemePreference>[]>(() => [
    { value: 'light', label: this.lightLabel(), icon: LucideSun.icon },
    { value: 'dark', label: this.darkLabel(), icon: LucideMoon.icon },
    { value: 'system', label: this.systemLabel(), icon: LucideMonitor.icon },
  ]);

  readonly cycleAriaLabel = computed(() => {
    const pref = this.theme.preference();
    const activeLabel = pref === 'light' ? this.lightLabel() : pref === 'dark' ? this.darkLabel() : this.systemLabel();
    const base = this.ariaLabel();
    return base && activeLabel ? `${base}: ${activeLabel}` : base || activeLabel;
  });
}
