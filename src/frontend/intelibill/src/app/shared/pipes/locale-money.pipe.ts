import { type PipeTransform, Pipe, inject } from '@angular/core';

import { LocaleFormattingService } from '../../core/i18n/locale-formatting.service';

// eslint-disable-next-line @angular-eslint/no-pipe-impure -- A locale change must refresh the display even when the value stays the same.
@Pipe({ name: 'localeMoney', standalone: true, pure: false })
export class LocaleMoneyPipe implements PipeTransform {
  private readonly formatter = inject(LocaleFormattingService);

  transform(value: number | null | undefined): string {
    return this.formatter.formatMoney(value);
  }
}
