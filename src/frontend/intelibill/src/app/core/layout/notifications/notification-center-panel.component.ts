import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideAlertCircle,
  LucideBell,
  LucideCheckCircle2,
  LucideDownload,
  LucideInbox,
  LucideLoader2,
  LucideRefreshCw,
  LucideX,
} from '@lucide/angular';

import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import type { NotificationCategory, NotificationItem } from '../../notifications/notification.models';

@Component({
  selector: 'app-notification-center-panel',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    IbButtonDirective,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbTagComponent,
    LocaleInstantPipe,
    LucideAlertCircle,
    LucideBell,
    LucideCheckCircle2,
    LucideDownload,
    LucideLoader2,
    LucideRefreshCw,
    LucideX,
    TranslocoPipe,
  ],
  templateUrl: './notification-center-panel.component.html',
  styleUrl: './notification-center-panel.component.scss',
})
export class NotificationCenterPanelComponent {
  readonly items = input.required<readonly NotificationItem[]>();
  readonly categories = input<readonly NotificationCategory[]>([]);
  readonly unreadCount = input(0);
  readonly loading = input(false);
  readonly errorKey = input('');

  readonly refreshRequested = output<void>();
  readonly markAllReadRequested = output<void>();
  readonly itemRead = output<NotificationItem>();
  readonly actionTriggered = output<NotificationItem>();
  readonly closeRequested = output<void>();

  readonly emptyIcon = LucideInbox.icon;
  readonly selectedCategory = signal<NotificationCategory | 'all'>('all');

  readonly showCategoryFilter = computed(() => this.categories().length > 1);

  readonly activeCategory = computed<NotificationCategory | 'all'>(() => {
    const selected = this.selectedCategory();
    if (selected === 'all' || this.categories().includes(selected)) {
      return selected;
    }
    return 'all';
  });

  readonly visibleItems = computed<readonly NotificationItem[]>(() => {
    const category = this.activeCategory();
    const allItems = this.items();
    return category === 'all' ? allItems : allItems.filter((item) => item.category === category);
  });

  readonly showInitialLoading = computed(() => this.loading() && this.visibleItems().length === 0);

  selectCategory(category: NotificationCategory | 'all'): void {
    this.selectedCategory.set(category);
  }

  onActionClick(item: NotificationItem): void {
    this.actionTriggered.emit(item);
  }

  onMarkRead(item: NotificationItem): void {
    if (item.unread) {
      this.itemRead.emit(item);
    }
  }
}
