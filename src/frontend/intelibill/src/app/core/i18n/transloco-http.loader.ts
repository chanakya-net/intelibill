import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';

import type { Translation, TranslocoLoader } from '@jsverse/transloco';
import type { Observable } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class TranslocoHttpLoader implements TranslocoLoader {
  private readonly http = inject(HttpClient);

  /**
   * `no-cache` because the file keeps its URL across builds, and earlier servers sent it with a
   * year-long max-age: a device without the offline pack, whose worker passes the request through
   * to the browser cache, would otherwise read the previous build's translations after an update.
   */
  getTranslation(lang: string): Observable<Translation> {
    return this.http.get<Translation>(`assets/i18n/${lang}.json`, { cache: 'no-cache' });
  }
}
