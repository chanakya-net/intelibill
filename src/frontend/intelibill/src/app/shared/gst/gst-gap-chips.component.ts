import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import {
  EMPTY_GST_GAP_COUNTS,
  type GstCatalogueGap,
  type GstGapCounts,
} from './gst-supply-class';

interface GapChip {
  readonly value: GstCatalogueGap;
  readonly labelKey: string;
  readonly count: number;
}

@Component({
  selector: 'app-gst-gap-chips',
  standalone: true,
  imports: [TranslocoPipe],
  templateUrl: './gst-gap-chips.component.html',
  styleUrl: './gst-gap-chips.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GstGapChipsComponent {
  readonly counts = input<GstGapCounts>(EMPTY_GST_GAP_COUNTS);
  readonly activeGap = input<GstCatalogueGap | null>(null);
  readonly gapChange = output<GstCatalogueGap | null>();

  readonly chips = computed<readonly GapChip[]>(() => {
    const counts = this.counts();
    return [
      { value: 'MissingHsn', labelKey: 'gst.gaps.missingHsn', count: counts.missingHsn },
      { value: 'ShortHsn', labelKey: 'gst.gaps.shortHsn', count: counts.shortHsn },
      { value: 'ClassRequired', labelKey: 'gst.gaps.classRequired', count: counts.classRequired },
    ];
  });

  readonly hasAnyGap = computed(() => {
    const counts = this.counts();
    return counts.missingHsn + counts.shortHsn + counts.classRequired > 0;
  });

  onToggle(gap: GstCatalogueGap): void {
    this.gapChange.emit(this.activeGap() === gap ? null : gap);
  }
}
