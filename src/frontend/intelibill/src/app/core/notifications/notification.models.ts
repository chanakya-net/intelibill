import { InjectionToken, type Signal } from '@angular/core';
import type { ExportJobDto } from '@intelibill/api';
import type { IbTagTone } from '@intelibill/ui';

export type NotificationCategory = 'export' | 'system' | 'stock' | 'gst' | 'licence';

export type NotificationActionKind = 'download' | 'retry' | 'navigate';

export interface NotificationItemAction {
  readonly kind: NotificationActionKind;
  readonly labelKey: string;
  readonly busy?: boolean;
}

export type ExportNotificationKind =
  | 'export-queued'
  | 'export-running'
  | 'export-ready'
  | 'export-failed'
  | 'export-expired';

export interface BaseNotificationItem {
  readonly id: string;
  readonly category: NotificationCategory;
  readonly tone: IbTagTone;
  readonly statusKey: string;
  readonly titleKey: string;
  readonly titleParams?: Readonly<Record<string, string | number>>;
  readonly detailKey?: string;
  readonly detailParams?: Readonly<Record<string, string | number>>;
  readonly fileName?: string | null;
  readonly createdAt: string;
  readonly unread: boolean;
  readonly inProgress?: boolean;
  readonly action?: NotificationItemAction;
}

export interface ExportNotificationItem extends BaseNotificationItem {
  readonly category: 'export';
  readonly kind: ExportNotificationKind;
  readonly payload: ExportJobDto;
}

export interface GenericNotificationItem extends BaseNotificationItem {
  readonly category: Exclude<NotificationCategory, 'export'>;
  readonly kind: string;
  readonly payload: Readonly<Record<string, unknown>>;
}

export type NotificationItem = ExportNotificationItem | GenericNotificationItem;

export interface NotificationSource {
  readonly category: NotificationCategory;
  readonly items: Signal<readonly NotificationItem[]>;
  readonly loading: Signal<boolean>;
  readonly errorKey: Signal<string>;
  refresh(): void;
  handleAction?(item: NotificationItem): void | Promise<void>;
}

export const NOTIFICATION_SOURCES = new InjectionToken<readonly NotificationSource[]>(
  'NOTIFICATION_SOURCES',
);
