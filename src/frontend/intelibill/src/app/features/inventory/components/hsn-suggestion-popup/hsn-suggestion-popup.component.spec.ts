import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { vi } from 'vitest';

import type { HsnSuggestion } from '../../services/inventory.models';
import { HsnSuggestionPopupComponent } from './hsn-suggestion-popup.component';
import { requiredValue } from '../../../../../../tests/helpers/required-value';

@Component({
  standalone: true,
  imports: [HsnSuggestionPopupComponent],
  template: `
    <input id="other-field" />
    <input #hsn id="hsn-field" />
    <app-hsn-suggestion-popup
      [anchor]="hsn"
      [suggestions]="suggestions()"
      (selected)="picked.set($event)"
      (dismissed)="dismissals.set(dismissals() + 1)"
    />
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class HostComponent {
  readonly suggestions = signal<readonly HsnSuggestion[]>([]);
  readonly picked = signal<HsnSuggestion | null>(null);
  readonly dismissals = signal(0);
}

const PEN: readonly HsnSuggestion[] = [
  { hsnCode: '96081019', gstRate: 18 },
  { hsnCode: '96083011', gstRate: 18 },
  { hsnCode: '96083019', gstRate: 5 },
];

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('HsnSuggestionPopupComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [
        HostComponent,
        TranslocoTestingModule.forRoot({
          langs: {
            en: {
              hsn: {
                suggestionListLabel: 'HSN code and GST rate suggestions',
                suggestionOption: '{{ hsnCode }} · GST {{ gstRate }}%',
              },
            },
          },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
          preloadLangs: true,
        }),
      ],
    });
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.nativeElement.remove();
    TestBed.resetTestingModule();
  });

  const listbox = (): HTMLElement | null => document.querySelector<HTMLElement>('[role="listbox"]');
  const options = (): HTMLElement[] =>
    Array.from(document.querySelectorAll<HTMLElement>('[role="listbox"] [role="option"]'));
  const field = (id: string): HTMLInputElement =>
    fixture.nativeElement.querySelector(`#${id}`) as HTMLInputElement;

  async function open(suggestions: readonly HsnSuggestion[] = PEN): Promise<void> {
    host.suggestions.set(suggestions);
    await settle();
  }

  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function press(key: string): Promise<KeyboardEvent> {
    const event = new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true });
    requiredValue(listbox()).dispatchEvent(event);
    await settle();
    return event;
  }

  const highlighted = (): string | undefined =>
    options()
      .find((option) => option.getAttribute('aria-selected') === 'true')
      ?.getAttribute('data-hsn-code') ?? undefined;

  it('stays closed when there is nothing to choose between', async () => {
    await open([]);
    expect(listbox()).toBeNull();

    await open([PEN[0]]);
    expect(listbox()).toBeNull();
  });

  it('opens a labelled listbox with one option per pair, in the given order', async () => {
    await open();

    expect(listbox()).not.toBeNull();
    expect(requiredValue(listbox()).getAttribute('aria-label')).toBe('HSN code and GST rate suggestions');
    expect(options().map((option) => option.textContent?.trim())).toEqual([
      '96081019 · GST 18%',
      '96083011 · GST 18%',
      '96083019 · GST 5%',
    ]);
  });

  it('highlights the first row, points the active descendant at it and takes focus', async () => {
    await open();

    const [first, second] = options();
    expect(first.id).toBeTruthy();
    expect(requiredValue(listbox()).getAttribute('aria-activedescendant')).toBe(first.id);
    expect(first.getAttribute('aria-selected')).toBe('true');
    expect(second.getAttribute('aria-selected')).toBe('false');
    expect(document.activeElement).toBe(listbox());
  });

  it('brings the HSN field into view before it opens', async () => {
    const scrollIntoView = vi.fn();
    field('hsn-field').scrollIntoView = scrollIntoView;

    await open([PEN[0]]);
    expect(scrollIntoView).not.toHaveBeenCalled();

    await open();
    expect(scrollIntoView).toHaveBeenCalledWith({ block: 'center' });
  });

  it('moves the highlight with the arrow keys and wraps at both ends', async () => {
    await open();

    await press('ArrowDown');
    expect(highlighted()).toBe('96083011');
    expect(requiredValue(listbox()).getAttribute('aria-activedescendant')).toBe(options()[1].id);

    await press('ArrowDown');
    await press('ArrowDown');
    expect(highlighted()).toBe('96081019');

    await press('ArrowUp');
    expect(highlighted()).toBe('96083019');

    await press('Home');
    expect(highlighted()).toBe('96081019');

    await press('End');
    expect(highlighted()).toBe('96083019');
  });

  it('selects the highlighted pair with Enter, closes, and returns focus to the form', async () => {
    field('other-field').focus();
    await open();
    await press('ArrowDown');

    const enter = await press('Enter');

    expect(host.picked()).toEqual({ hsnCode: '96083011', gstRate: 18 });
    expect(host.dismissals()).toBe(0);
    expect(enter.defaultPrevented).toBe(true);
    expect(listbox()).toBeNull();
    expect(document.activeElement).toBe(field('other-field'));
  });

  it('closes on Escape without selecting anything and returns focus to the form', async () => {
    field('other-field').focus();
    await open();
    await press('ArrowDown');

    const escape = await press('Escape');

    expect(host.picked()).toBeNull();
    expect(host.dismissals()).toBe(1);
    expect(escape.defaultPrevented).toBe(true);
    expect(listbox()).toBeNull();
    expect(document.activeElement).toBe(field('other-field'));
  });

  it('returns focus to the HSN field when nothing in the form had focus', async () => {
    (document.activeElement as HTMLElement | null)?.blur();
    await open();

    await press('Enter');

    expect(document.activeElement).toBe(field('hsn-field'));
  });

  it('selects a row on mouse click', async () => {
    await open();

    options()[2].click();
    await settle();

    expect(host.picked()).toEqual({ hsnCode: '96083019', gstRate: 5 });
    expect(listbox()).toBeNull();
  });

  it('highlights the first row again when a new list arrives', async () => {
    await open();
    await press('ArrowDown');
    await press('Escape');

    await open([
      { hsnCode: '10063020', gstRate: 5 },
      { hsnCode: '10063020', gstRate: 0 },
    ]);

    expect(options()).toHaveLength(2);
    expect(options()[0].getAttribute('aria-selected')).toBe('true');
    expect(new Set(options().map((option) => option.id)).size).toBe(2);
  });
});
