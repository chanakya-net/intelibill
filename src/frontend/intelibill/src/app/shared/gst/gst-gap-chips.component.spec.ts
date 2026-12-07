import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it, vi } from 'vitest';

import { GstGapChipsComponent } from './gst-gap-chips.component';

describe('GstGapChipsComponent', () => {
  function setup(counts = { missingHsn: 2, shortHsn: 1, classRequired: 3 }, activeGap: 'MissingHsn' | null = null) {
    TestBed.configureTestingModule({
      imports: [
        GstGapChipsComponent,
        TranslocoTestingModule.forRoot({
          langs: {
            'en-IN': {
              gst: {
                gaps: {
                  title: 'GST catalogue check',
                  missingHsn: 'Missing HSN',
                  shortHsn: 'Short HSN',
                  classRequired: '0% needs class',
                  none: 'No GST gaps found',
                },
              },
            },
          },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
          preloadLangs: true,
        }),
      ],
    });

    const fixture = TestBed.createComponent(GstGapChipsComponent);
    fixture.componentRef.setInput('counts', counts);
    fixture.componentRef.setInput('activeGap', activeGap);
    fixture.detectChanges();
    return fixture;
  }

  it('renders counts and toggles active gap filter', () => {
    const fixture = setup();
    const emitted: unknown[] = [];
    fixture.componentInstance.gapChange.subscribe((gap) => emitted.push(gap));

    const buttons = fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>;
    expect(buttons).toHaveLength(3);
    expect(buttons[0].textContent).toContain('2');
    expect(buttons[1].textContent).toContain('1');
    expect(buttons[2].textContent).toContain('3');

    buttons[0].click();
    expect(emitted).toEqual(['MissingHsn']);

    fixture.componentRef.setInput('activeGap', 'MissingHsn');
    fixture.detectChanges();
    expect(buttons[0].getAttribute('aria-pressed')).toBe('true');

    buttons[0].click();
    expect(emitted).toEqual(['MissingHsn', null]);
  });

  it('shows the empty message when all gap counts are zero', () => {
    const fixture = setup({ missingHsn: 0, shortHsn: 0, classRequired: 0 }, null);
    const spy = vi.fn();
    fixture.componentInstance.gapChange.subscribe(spy);

    expect(fixture.nativeElement.querySelectorAll('button')).toHaveLength(0);
    expect(fixture.nativeElement.textContent).toContain('No GST gaps found');
    expect(spy).not.toHaveBeenCalled();
  });
});
