import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'ib-kbd',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'ib-kbd-group',
    'aria-hidden': 'true',
  },
  templateUrl: './ib-kbd.component.html',
})
export class IbKbdComponent {
  readonly keys = input.required<string | readonly string[]>();

  readonly tokens = computed<readonly string[]>(() => {
    const raw = this.keys();
    if (Array.isArray(raw)) {
      return raw;
    }
    return String(raw)
      .split('+')
      .map((part) => part.trim())
      .filter((part) => part.length > 0);
  });
}
