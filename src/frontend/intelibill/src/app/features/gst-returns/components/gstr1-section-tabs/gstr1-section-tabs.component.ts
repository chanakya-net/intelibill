import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  viewChildren,
} from '@angular/core';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import {
  GSTR1_SECTION_ORDER,
  type Gstr1SectionCountsDto,
  type Gstr1SectionId,
} from '../../services/gst-returns.models';

export interface Gstr1SectionTabItem {
  readonly id: Gstr1SectionId;
  readonly label: string;
  readonly count: number;
  readonly active: boolean;
  readonly empty: boolean;
}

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
  imports: [TranslocoPipe],
  templateUrl: './gstr1-section-tabs.component.html',
  styleUrl: './gstr1-section-tabs.component.scss',
})
export class Gstr1SectionTabsComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly tabButtons = viewChildren<ElementRef<HTMLButtonElement>>('tabBtn');

  readonly activeSection = input.required<Gstr1SectionId>();
  readonly counts = input<Gstr1SectionCountsDto | null>(null);
  readonly locale = input('en-IN');

  readonly sectionChange = output<Gstr1SectionId>();

  readonly tabs = computed<readonly Gstr1SectionTabItem[]>(() => {
    this.locale();
    const counts = this.counts();
    const active = this.activeSection();
    return GSTR1_SECTION_ORDER.map((section) => {
      const count = counts ? counts[section] : 0;
      return {
        id: section,
        label: this.transloco.translate(SECTION_LABEL_KEYS[section]),
        count,
        active: section === active,
        empty: count === 0,
      };
    });
  });

  onSelect(section: Gstr1SectionId): void {
    if (section !== this.activeSection()) {
      this.sectionChange.emit(section);
    }
  }

  onTabKeydown(event: KeyboardEvent, index: number): void {
    const items = this.tabs();
    let targetIndex: number | null = null;
    if (event.key === 'ArrowRight') {
      targetIndex = (index + 1) % items.length;
    } else if (event.key === 'ArrowLeft') {
      targetIndex = (index - 1 + items.length) % items.length;
    } else if (event.key === 'Home') {
      targetIndex = 0;
    } else if (event.key === 'End') {
      targetIndex = items.length - 1;
    }
    if (targetIndex === null) {
      return;
    }
    event.preventDefault();
    const next = items[targetIndex];
    this.sectionChange.emit(next.id);
    this.tabButtons()[targetIndex]?.nativeElement.focus();
  }
}
