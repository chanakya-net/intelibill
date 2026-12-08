import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, describe, expect, it } from 'vitest';

import { TranslocoHttpLoader } from './transloco-http.loader';

describe('TranslocoHttpLoader', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    TestBed.resetTestingModule();
  });

  function createSut(): { loader: TranslocoHttpLoader; http: HttpTestingController } {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    return { loader: TestBed.inject(TranslocoHttpLoader), http: TestBed.inject(HttpTestingController) };
  }

  it('loads the language file from the i18n assets', async () => {
    const { loader, http } = createSut();

    const translation = firstValueFrom(loader.getTranslation('hi-IN'));
    http.expectOne('assets/i18n/hi-IN.json').flush({ greeting: 'नमस्ते' });

    expect(await translation).toEqual({ greeting: 'नमस्ते' });
  });

  it('revalidates the file with the server instead of trusting a cached copy from an earlier build', () => {
    const { loader, http } = createSut();

    void firstValueFrom(loader.getTranslation('en-IN'));
    const request = http.expectOne('assets/i18n/en-IN.json');

    expect(request.request.cache).toBe('no-cache');
    request.flush({});
  });
});
