import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { IbSegmentedControlComponent, type IbSegmentedOption } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import {
  GSTR1_SECTION_ORDER,
  type Gstr1SectionCountsDto,
  type Gstr1SectionId,
} from '../../services/gst-returns.models';

const SECTION_LABEL_KEYS: Readonly<Record<Gstr1SectionId, string>> = {
  b2b: 'gstReturns.gstr1.sections.b2b',
  b2cl: 'gstReturns.gstr1.sections.b2cl',
  b2cs: 'gstReturns.gstr1.sections.b2cs',
  cdnr: 'gstReturns.gstr1.sections.cdnr',
  cdnur: 'gstReturns.gstr1.sections.cdnur',
  exemp: 'gstReturns.gstr1.sections.exemp',
  hsnB2b: 'gstReturns.gstr1.sections.hsnB2b',
  hsnB2c: 'gstReturns.gstr1.sections.hsnB2c',
  docs: 'gstReturns.gstr1.sections.docs',
};

@Component({
  selector: 'app-gstr1-section-tabs',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbSegmentedControlComponent, TranslocoPipe],
  template: `
    <div class="gstr1-section-tabs">
      <ib-segmented-control
        [options]="options()"
        [value]="activeSection()"
        [ariaLabel]="'gstReturns.gstr1.sectionsAria' | transloco"
        (valueChange)="sectionChange.emit($event)"
      />
    </div>
  `,
  styleUrl: './gstr1-section-tabs.component.scss',
})
export class Gstr1SectionTabsComponent {
  private readonly transloco = inject(TranslocoService);

  readonly activeSection = input.required<Gstr1SectionId>();
  readonly counts = input<Gstr1SectionCountsDto | null>(null);
  readonly locale = input('en-IN');

  readonly sectionChange = output<Gstr1SectionId>();

  readonly options = computed<readonly IbSegmentedOption<Gstr1SectionId>[]>(() => {
    this.locale();
    const counts = this.counts();
    return GSTR1_SECTION_ORDER.map((section) => {
      const label = this.transloco.translate(SECTION_LABEL_KEYS[section]);
      const count = counts ? counts[section] : 0;
      return {
        value: section,
        label: this.transloco.translate('gstReturns.gstr1.sectionTabLabel', { label, count }),
      };
    });
  });
}
