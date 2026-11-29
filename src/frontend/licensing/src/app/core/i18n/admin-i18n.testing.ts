import { TranslocoTestingModule } from '@jsverse/transloco';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';

export function adminTestI18n() {
  return TranslocoTestingModule.forRoot({
    langs: { 'en-IN': en, 'hi-IN': hi },
    translocoConfig: { availableLangs: ['en-IN', 'hi-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
    preloadLangs: true,
  });
}
