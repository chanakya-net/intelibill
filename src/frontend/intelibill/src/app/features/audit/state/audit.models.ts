import type {
  AuditEventDto,
  AuditSearchExportJobParameters,
  ListAuditEventsQuery,
} from '@intelibill/api';
import { problemCode } from '@intelibill/api';

import { hasProblemCode } from '../../../shared/utils/problem-code.util';
import { formatLocalIsoDate, parseDateOnlyAsLocalDate } from '../../../shared/utils/date-time.util';

export const DEFAULT_AUDIT_SEARCH_WINDOW_DAYS = 7;
export const MAX_AUDIT_SEARCH_RANGE_DAYS = 366;
export const DEFAULT_AUDIT_PAGE_LIMIT = 50;

const MS_PER_DAY = 86_400_000;

export interface AuditFilters {
  readonly fromDate: string;
  readonly toDate: string;
  readonly action: string;
  readonly entityType: string;
  readonly entityId: string;
  readonly actorUserId: string;
}

export interface AuditActorOption {
  readonly userId: string;
  readonly displayName: string;
  readonly role: string;
}

export const EMPTY_AUDIT_FILTERS: AuditFilters = {
  fromDate: '',
  toDate: '',
  action: '',
  entityType: '',
  entityId: '',
  actorUserId: '',
};

export const KNOWN_AUDIT_ENTITY_TYPES: readonly string[] = [
  'BankAccount',
  'BatchDisposition',
  'CreditNote',
  'Customer',
  'DiscountRule',
  'Expense',
  'ExportJob',
  'GstReturn',
  'Gstr2b',
  'Gstr2bStatement',
  'InventoryAdjustment',
  'Item',
  'OfflineSubmission',
  'PaymentReceipt',
  'PostingPeriod',
  'ProfitLossExport',
  'PurchaseOrder',
  'Sale',
  'SaleReturn',
  'SalesExport',
  'Service',
  'Shop',
  'ShopInvitation',
  'ShopMembership',
  'Supplier',
  'SupplierBill',
  'SupplierReturn',
  'TallyExport',
  'TallyExportBatch',
  'Till',
];

export const KNOWN_AUDIT_ACTIONS: readonly string[] = [
  'AuditLog.Viewed',
  'AuditSearch.Requested',
  'AuditSearch.ResultDownloaded',
  'BankAccount.Created',
  'BankAccount.Updated',
  'BankAccount.Deactivated',
  'Customer.Created',
  'Customer.Updated',
  'DiscountRule.Created',
  'DiscountRule.Updated',
  'DiscountRule.Deactivated',
  'Expense.Recorded',
  'Expense.Corrected',
  'ExportJob.Requested',
  'ExportJob.FileDownloaded',
  'GstReturn.Prepared',
  'GstReturn.Filed',
  'GstReturn.FileDownloaded',
  'Gstr2b.SourceDownloaded',
  'InventoryAdjustment.Recorded',
  'Item.Created',
  'Item.Updated',
  'Item.Deactivated',
  'Member.Invited',
  'Member.RoleChanged',
  'Member.Removed',
  'Invitation.Revoked',
  'Invitation.Accepted',
  'PostingPeriod.Closed',
  'PostingPeriod.Reopened',
  'Sale.Recorded',
  'Sale.Cancelled',
  'SaleReturn.Recorded',
  'SaleReturn.Voided',
  'Shop.Updated',
  'Supplier.Created',
  'Supplier.Updated',
  'SupplierBill.Booked',
  'SupplierBill.Voided',
  'SyncExport.Downloaded',
  'TallyExport.FileDownloaded',
  'Till.Opened',
  'Till.Closed',
];

export function toStartOfDayUtcIso(dateOnly: string): string | undefined {
  const trimmed = dateOnly.trim();
  if (!trimmed) {
    return undefined;
  }
  const date = parseDateOnlyAsLocalDate(trimmed);
  if (Number.isNaN(date.getTime())) {
    return undefined;
  }
  date.setHours(0, 0, 0, 0);
  return date.toISOString();
}

export function toEndOfDayUtcIso(dateOnly: string): string | undefined {
  const trimmed = dateOnly.trim();
  if (!trimmed) {
    return undefined;
  }
  const date = parseDateOnlyAsLocalDate(trimmed);
  if (Number.isNaN(date.getTime())) {
    return undefined;
  }
  date.setHours(23, 59, 59, 999);
  return date.toISOString();
}

export function buildAuditEventsQuery(
  filters: AuditFilters,
  cursor?: string | null,
  limit = DEFAULT_AUDIT_PAGE_LIMIT,
): ListAuditEventsQuery {
  const from = toStartOfDayUtcIso(filters.fromDate);
  const to = toEndOfDayUtcIso(filters.toDate);
  const action = filters.action.trim() || undefined;
  const entityType = filters.entityType.trim() || undefined;
  const entityId = filters.entityId.trim() || undefined;
  const actorUserId = filters.actorUserId.trim() || undefined;
  const nextCursor = cursor?.trim() || undefined;

  return {
    ...(from ? { from } : {}),
    ...(to ? { to } : {}),
    ...(action ? { action } : {}),
    ...(entityType ? { entityType } : {}),
    ...(entityId ? { entityId } : {}),
    ...(actorUserId ? { actorUserId } : {}),
    ...(nextCursor ? { cursor: nextCursor } : {}),
    limit,
  };
}

export function buildAuditSearchParameters(
  filters: AuditFilters,
): AuditSearchExportJobParameters | null {
  const from = toStartOfDayUtcIso(filters.fromDate);
  const to = toEndOfDayUtcIso(filters.toDate);
  if (!from || !to) {
    return null;
  }

  const action = filters.action.trim() || undefined;
  const entityType = filters.entityType.trim() || undefined;
  const entityId = filters.entityId.trim() || undefined;
  const actorUserId = filters.actorUserId.trim() || undefined;

  return {
    from,
    to,
    ...(action ? { action } : {}),
    ...(entityType ? { entityType } : {}),
    ...(entityId ? { entityId } : {}),
    ...(actorUserId ? { actorUserId } : {}),
  };
}

export function mergeAndSortAuditEvents(
  existing: readonly AuditEventDto[],
  incoming: readonly AuditEventDto[],
): readonly AuditEventDto[] {
  const byId = new Map<string, AuditEventDto>();
  for (const item of existing) {
    byId.set(item.id, item);
  }
  for (const item of incoming) {
    if (!byId.has(item.id)) {
      byId.set(item.id, item);
    }
  }

  return Array.from(byId.values()).sort(compareAuditEventsDesc);
}

export function isDateOutsideSearchWindow(
  fromDate: string,
  searchWindowDays: number,
  now: Date = new Date(),
): boolean {
  const fromIso = toStartOfDayUtcIso(fromDate);
  if (!fromIso) {
    return false;
  }
  const fromMs = Date.parse(fromIso);
  const cutoffMs = now.getTime() - searchWindowDays * MS_PER_DAY;
  return fromMs < cutoffMs;
}

export function isSearchRangeTooLarge(
  fromDate: string,
  toDate: string,
  maxDays = MAX_AUDIT_SEARCH_RANGE_DAYS,
): boolean {
  const fromIso = toStartOfDayUtcIso(fromDate);
  const toIso = toEndOfDayUtcIso(toDate);
  if (!fromIso || !toIso) {
    return false;
  }
  const spanMs = Date.parse(toIso) - Date.parse(fromIso);
  return spanMs > maxDays * MS_PER_DAY;
}

export function isDateRangeInverted(fromDate: string, toDate: string): boolean {
  return Boolean(fromDate && toDate && fromDate > toDate);
}

export function defaultOlderSearchDates(
  searchWindowDays: number,
  now: Date = new Date(),
): { readonly fromDate: string; readonly toDate: string } {
  const to = new Date(now);
  to.setDate(to.getDate() - Math.max(1, searchWindowDays));
  const from = new Date(to);
  from.setDate(from.getDate() - 30);

  return {
    fromDate: formatLocalIsoDate(from),
    toDate: formatLocalIsoDate(to),
  };
}

export function isAuditWindowExceededError(error: unknown): boolean {
  if (hasProblemCode(error, 'Audit.WindowExceeded')) {
    return true;
  }
  const wrapper = error as { readonly error?: unknown } | null;
  return problemCode(wrapper?.error ?? error) === 'Audit.WindowExceeded';
}

function compareAuditEventsDesc(left: AuditEventDto, right: AuditEventDto): number {
  const leftTime = Date.parse(left.occurredAt);
  const rightTime = Date.parse(right.occurredAt);
  if (!Number.isNaN(leftTime) && !Number.isNaN(rightTime) && leftTime !== rightTime) {
    return rightTime - leftTime;
  }
  const isoDiff = right.occurredAt.localeCompare(left.occurredAt);
  if (isoDiff !== 0) {
    return isoDiff;
  }
  return right.id.localeCompare(left.id);
}
