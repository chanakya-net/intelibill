import type { ScopeOwner } from '../../../core/context/shop-scope';

export const GSTR2B_UPLOAD_FILE_LIMIT = 16 * 1024 * 1024 - 1024;
export const GSTR2B_ERRORS = 'apiErrors.gstr2b.';

export function validateGstr2bUpload(name: string, raw: string, period: string): string {
  if (!name.toLowerCase().endsWith('.json')) return GSTR2B_ERRORS + 'UnsupportedFormat';
  try {
    const statement = JSON.parse(raw);
    if (typeof statement !== 'object' || statement === null || Array.isArray(statement)) {
      return GSTR2B_ERRORS + 'UploadInvalid';
    }
    const portalPeriod = statement.data?.rtnprd;
    const [year, month] = period.split('-');
    return typeof portalPeriod === 'string' && portalPeriod !== month + year ? GSTR2B_ERRORS + 'PeriodMismatch' : '';
  } catch {
    return GSTR2B_ERRORS + 'UnreadableDocument';
  }
}

interface PendingImport {
  readonly operationId: string;
  readonly storageKey: string;
  readonly body: string;
}

type ImportStorage = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;
const operationPattern = /^[\da-f]{8}-[\da-f]{4}-8[\da-f]{3}-[89ab][\da-f]{3}-[\da-f]{12}$/;

export async function prepareGstr2bImport(
  storage: ImportStorage,
  owner: ScopeOwner,
  period: string,
  currentImportId: string | null,
  raw: string,
): Promise<PendingImport> {
  const fingerprint = await gstr2bOperationId(owner, ['upload-file', period, raw]);
  const candidate = await gstr2bOperationId(owner, ['import', currentImportId, fingerprint]);
  const storageKey = `intelibill.gstr2b.pending.v1:${fingerprint}`;

  // Only the opaque fingerprint and operation ID survive reload. Reselecting the file rebuilds the body.
  const prior = storage.getItem(storageKey);
  const operationId = prior && operationPattern.test(prior) ? prior : candidate;
  storage.setItem(storageKey, operationId);

  const body = `{"operationId":"${operationId}","period":${JSON.stringify(period)},"format":"json","document":${raw}}`;
  return { operationId, storageKey, body };
}

export function settleGstr2bUpload(storage: ImportStorage, intent: PendingImport): void {
  try {
    if (storage.getItem(intent.storageKey) === intent.operationId) storage.removeItem(intent.storageKey);
  } catch {
    // The confirmed key is still safe to replay if clearing browser storage fails.
  }
}

export async function gstr2bOperationId(owner: ScopeOwner, intent: readonly unknown[]): Promise<string> {
  const input = new TextEncoder().encode(JSON.stringify(['gstr2b', owner.shopId, owner.userId, ...intent]));
  const bytes = new Uint8Array(await crypto.subtle.digest('SHA-256', input));
  bytes[6] = (bytes[6] & 0x0f) | 0x80;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  return [bytes.slice(0, 4), bytes.slice(4, 6), bytes.slice(6, 8), bytes.slice(8, 10), bytes.slice(10, 16)]
    .map((part) => Array.from(part, (byte) => byte.toString(16).padStart(2, '0')).join(''))
    .join('-');
}
