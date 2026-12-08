import type { IbTagTone } from '@intelibill/ui';

import { KNOWN_AUDIT_ACTIONS, KNOWN_AUDIT_ENTITY_TYPES } from './audit.models';

export {
  KNOWN_AUDIT_CHANGE_FIELDS,
  KNOWN_AUDIT_DETAIL_FIELDS,
  auditChangeFieldKey,
  auditDetailFieldKey,
} from './audit-detail-fields.util';
export {
  KNOWN_AUDIT_FIELD_VALUES,
  auditValueKey,
  toAuditSummaryPreview,
  type AuditSummaryPreviewItem,
} from './audit-value-labels.util';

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
  'licensing',
];

const KNOWN_ACTION_SET = new Set<string>(KNOWN_AUDIT_ACTIONS);
const KNOWN_ENTITY_TYPE_SET = new Set<string>(KNOWN_AUDIT_ENTITY_TYPES);
const KNOWN_CATEGORY_SET = new Set<string>(KNOWN_AUDIT_CATEGORIES);
const KNOWN_ACTOR_KIND_SET = new Set<string>(KNOWN_AUDIT_ACTOR_KINDS);
const KNOWN_ACTOR_ROLE_SET = new Set<string>(KNOWN_AUDIT_ACTOR_ROLES);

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
