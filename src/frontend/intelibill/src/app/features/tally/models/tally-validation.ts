const INVALID_NAME_CHARACTERS = /[\p{Cc}\p{Cs}\uFFFE\uFFFF]/u;

export function validTallyName(value: string): boolean {
  const trimmed = value.trim();
  return trimmed.length > 0 && trimmed.length <= 100 && !INVALID_NAME_CHARACTERS.test(value);
}

export function normalizeTallyRate(raw: string): string | null {
  const value = raw.trim();
  if (!/^(?:\d+(?:\.\d{0,4})?|\.\d{1,4})$/.test(value) || Number(value) > 100) return null;
  return String(Number(value));
}
