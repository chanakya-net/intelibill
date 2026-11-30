const SUFFIX = /^[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$/;

export function isBillingReference(value: unknown, prefix: string): value is string {
  return typeof value === 'string' && value.startsWith(prefix + '-') && SUFFIX.test(value.slice(prefix.length + 1));
}
