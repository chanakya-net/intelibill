import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';
import { LucideBell } from '@lucide/angular';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';
import { startWith } from 'rxjs';

import { NotificationCenterService } from '../../notifications/notification-center.service';
import { NotificationCenterPanelComponent } from './notification-center-panel.component';

@Component({
  selector: 'app-notification-bell',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    LucideBell,
    NotificationCenterPanelComponent,
  ],
  templateUrl: './notification-bell.component.html',
  styleUrl: './notification-bell.component.scss',
})
export class NotificationBellComponent {
  protected readonly center = inject(NotificationCenterService);
  private readonly transloco = inject(TranslocoService);
  private readonly bellTrigger = viewChild<ElementRef<HTMLButtonElement>>('bellTrigger');

  private readonly activeLang = toSignal(
    this.transloco.langChanges$.pipe(startWith(this.transloco.getActiveLang())),
    { initialValue: this.transloco.getActiveLang() },
  );

  protected readonly popoverOpen = signal(false);

  protected readonly unreadBadgeText = computed(() => {
    const count = this.center.unreadCount();
    return count > 99 ? '99+' : String(count);
  });

  protected readonly bellAriaLabel = computed(() => {
    this.activeLang();
    const count = this.center.unreadCount();
    if (count > 0) {
      return this.transloco.translate('notifications.bell.ariaLabelUnread', { count });
    }
    return this.transloco.translate('notifications.bell.ariaLabel');
  });

  protected onPopoverStateChanged(state: 'open' | 'closed'): void {
    const open = state === 'open';
    if (this.popoverOpen() !== open) {
      this.popoverOpen.set(open);
    }
  }

  protected onPopoverClosed(): void {
    if (this.popoverOpen()) {
      this.popoverOpen.set(false);
    }
  }

  protected closePopover(): void {
    this.popoverOpen.set(false);
    this.bellTrigger()?.nativeElement.focus();
  }
}
