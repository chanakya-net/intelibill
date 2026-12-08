import type { IbTagTone } from '@intelibill/ui';

import { KNOWN_AUDIT_ACTIONS, KNOWN_AUDIT_ENTITY_TYPES } from './audit.models';

export interface AuditLabelOption {
  readonly value: string;
  readonly labelKey: string;
}

export const KNOWN_AUDIT_CATEGORIES: readonly string[] = [
  'Change',
  'Fact',
  'Read',
  'Access',
  'Settings',
];

export const KNOWN_AUDIT_ACTOR_KINDS: readonly string[] = [
  'User',
  'Device',
  'Service',
  'System',
];

export const KNOWN_AUDIT_ACTOR_ROLES: readonly string[] = [
  'Owner',
  'Manager',
  'Staff',
];

export const KNOWN_AUDIT_DETAIL_FIELDS: readonly string[] = [
  'acceptedAmount',
  'adjustmentNumber',
  'amount',
  'arn',
  'awaitingReview',
  'barcode',
  'basis',
  'batchNumber',
  'bookingDate',
  'businessDate',
  'cancellationReason',
  'cess',
  'cgst',
  'closeReason',
  'countedCash',
  'creditLimit',
  'delta',
  'direction',
  'documentCount',
  'documentDate',
  'documentNumber',
  'documentTotal',
  'documentType',
  'dueAmount',
  'effectiveAmount',
  'effectiveFrom',
  'expectedCash',
  'expenseDate',
  'expiresAt',
  'exportKind',
  'filedOn',
  'filingFrequency',
  'from',
  'fromRole',
  'fromStatus',
  'gstin',
  'igst',
  'invitedRole',
  'isOverdue',
  'isOverride',
  'itemName',
  'lineCount',
  'mode',
  'openingFloat',
  'orderDate',
  'outcome',
  'paidAmount',
  'payableAmount',
  'paymentMethod',
  'payoutAmount',
  'period',
  'periodEnd',
  'periodStart',
  'purchaseOrderNumber',
  'quantity',
  'reason',
  'receiptNumber',
  'recipientGstin',
  'reference',
  'remainingBalance',
  'report',
  'resolution',
  'returnNumber',
  'returnPeriod',
  'returnType',
  'reverseCharge',
  'role',
  'scope',
  'sgst',
  'source',
  'status',
  'supplierGstin',
  'taxTotal',
  'taxableTotal',
  'taxableValue',
  'tillName',
  'to',
  'toRole',
  'toStatus',
  'total',
  'totalCess',
  'totalCgst',
  'totalIgst',
  'totalQuantity',
  'totalRefund',
  'totalSgst',
  'totalTaxable',
  'treatment',
  'turnoverBand',
  'unitCost',
  'variance',
  'voidReason',
  'warningDays',
];

const KNOWN_ACTION_SET = new Set<string>(KNOWN_AUDIT_ACTIONS);
const KNOWN_ENTITY_TYPE_SET = new Set<string>(KNOWN_AUDIT_ENTITY_TYPES);
const KNOWN_CATEGORY_SET = new Set<string>(KNOWN_AUDIT_CATEGORIES);
const KNOWN_ACTOR_KIND_SET = new Set<string>(KNOWN_AUDIT_ACTOR_KINDS);
const KNOWN_ACTOR_ROLE_SET = new Set<string>(KNOWN_AUDIT_ACTOR_ROLES);
const KNOWN_DETAIL_FIELD_SET = new Set<string>(KNOWN_AUDIT_DETAIL_FIELDS);

export function toAuditActionSlug(action: string): string {
  return action.replaceAll('.', '_');
}

export function auditActionKey(action: string): string {
  return KNOWN_ACTION_SET.has(action) ? `audit.eventActions.${toAuditActionSlug(action)}` : '';
}

export function auditEntityTypeKey(entityType: string): string {
  return KNOWN_ENTITY_TYPE_SET.has(entityType) ? `audit.entityTypes.${entityType}` : '';
}

export function auditCategoryKey(category: string): string {
  return KNOWN_CATEGORY_SET.has(category) ? `audit.categories.${category}` : '';
}

export function auditActorKindKey(kind: string): string {
  return KNOWN_ACTOR_KIND_SET.has(kind) ? `audit.actorKinds.${kind}` : '';
}

export function auditActorRoleKey(role: string | null | undefined): string {
  return role && KNOWN_ACTOR_ROLE_SET.has(role) ? `audit.actorRoles.${role}` : '';
}

export function auditDetailFieldKey(field: string): string {
  return KNOWN_DETAIL_FIELD_SET.has(field) ? `audit.detailFields.${field}` : '';
}

export function auditCategoryTone(category: string): IbTagTone {
  switch (category) {
    case 'Fact':
      return 'success';
    case 'Read':
      return 'info';
    case 'Access':
      return 'warn';
    case 'Settings':
      return 'primary';
    default:
      return 'neutral';
  }
}

export const KNOWN_AUDIT_ACTION_OPTIONS: readonly AuditLabelOption[] = KNOWN_AUDIT_ACTIONS.map(
  (value) => ({
    value,
    labelKey: auditActionKey(value),
  }),
);

export const KNOWN_AUDIT_ENTITY_TYPE_OPTIONS: readonly AuditLabelOption[] =
  KNOWN_AUDIT_ENTITY_TYPES.map((value) => ({
    value,
    labelKey: auditEntityTypeKey(value),
  }));
