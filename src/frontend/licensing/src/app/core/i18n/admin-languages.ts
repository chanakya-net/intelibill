import { inject, type Signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';

export const ADMIN_NOTIFICATION_LANGUAGES = [
  { code: 'en-IN', label: 'English' },
  { code: 'hi-IN', label: 'हिंदी' },
  { code: 'ta-IN', label: 'தமிழ்' },
  { code: 'te-IN', label: 'తెలుగు' },
  { code: 'bn-IN', label: 'বাংলা' },
  { code: 'ml-IN', label: 'മലയാളം' },
  { code: 'kn-IN', label: 'ಕನ್ನಡ' },
  { code: 'mr-IN', label: 'मराठी' },
  { code: 'gu-IN', label: 'ગુજરાતી' },
] as const;

export const ADMIN_DEFAULT_LANGUAGE = 'en-IN';
export const ADMIN_SUPPORTED_LANGUAGE_CODES = ADMIN_NOTIFICATION_LANGUAGES.map((item) => item.code);

/**
 * The console's one active language, read from Transloco so every page, selector and `<html lang>` follows a
 * change made anywhere. Call in an injection context; changing it is `TranslocoService.setActiveLang`.
 */
export function injectAdminLanguage(): Signal<string> {
  const transloco = inject(TranslocoService);
  return toSignal(transloco.langChanges$, { initialValue: transloco.getActiveLang() || ADMIN_DEFAULT_LANGUAGE });
}

/** Emits after the active dictionary loads, including when a language change needs a network request. */
export function injectAdminTranslations() {
  return toSignal(inject(TranslocoService).selectTranslation());
}
