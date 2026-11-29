import { Directive, computed, input } from '@angular/core';

export type IbButtonVariant = 'primary' | 'secondary' | 'outline' | 'ghost' | 'danger' | 'danger-soft';
export type IbButtonSize = 'sm' | 'md' | 'lg' | 'icon';

@Directive({
  selector: 'button[ibButton], a[ibButton]',
  standalone: true,
  host: {
    '[class]': 'hostClass()',
    '[attr.aria-busy]': 'loading() ? "true" : null',
  },
})
export class IbButtonDirective {
  readonly variant = input<IbButtonVariant>('secondary');
  readonly size = input<IbButtonSize>('md');
  readonly loading = input(false);

  readonly hostClass = computed(() => {
    const classes = ['ib-btn', `ib-btn--${this.variant()}`];
    if (this.size() !== 'md') {
      classes.push(`ib-btn--${this.size()}`);
    }
    return classes.join(' ');
  });
}
