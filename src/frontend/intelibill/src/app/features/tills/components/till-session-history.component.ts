import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbEmptyStateComponent, IbPaginationComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCalendar, LucideUser, LucideWallet } from '@lucide/angular';
import type { Till, TillSession } from '../services/till.models';

@Component({
  selector: 'app-till-session-history',
  imports: [
    CurrencyPipe,
    FormsModule,
    IbButtonDirective,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbTagComponent,
    LucideCalendar,
    LucideUser,
    TranslocoPipe,
  ],
  templateUrl: './till-session-history.component.html',
  styleUrl: './till-session-history.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillSessionHistoryComponent {
  readonly history = input.required<TillSession[]>();
  readonly tills = input.required<Till[]>();
  readonly page = input.required<number>();
  readonly total = input.required<number>();
  readonly busy = input.required<boolean>();
  readonly selectedId = input.required<string>();
  readonly enabled = input.required<boolean>();
  readonly businessDate = input<string>();
  readonly selectSession = output<string>();
  readonly changePage = output<number>();
  readonly emptyIcon = LucideWallet.icon;
  readonly pageSize = 20;
  readonly showPagination = computed(() => this.page() > 1 || this.total() > this.pageSize);
  readonly mobileFilters = signal(false);
  readonly statusFilter = signal<'all' | 'open' | 'review' | 'closed'>('all');
  readonly counterFilter = signal('');

  readonly overdueIds = computed(() => {
    const today = this.businessDate();
    return new Set(
      this.history()
        .filter((s) => today && s.state === 'Open' && s.businessDate !== today)
        .map((s) => s.id),
    );
  });
  readonly openSessionCount = computed(() => this.history().filter((s) => s.state === 'Open').length);
  readonly reviewSessionCount = computed(() => this.history().filter((session) => session.awaitingReview).length);

  readonly counterNames = computed(() => {
    const names = new Set<string>();
    for (const till of this.tills()) {
      names.add(till.name);
    }
    for (const session of this.history()) {
      names.add(session.tillName);
    }
    return [...names].sort((a, b) => a.localeCompare(b));
  });

  readonly filteredHistory = computed(() => {
    const status = this.statusFilter();
    const counter = this.counterFilter();
    return this.history().filter((session) => {
      if (counter && session.tillName !== counter) {
        return false;
      }
      if (status === 'open') {
        return session.state === 'Open';
      }
      if (status === 'review') {
        return session.awaitingReview;
      }
      if (status === 'closed') {
        return session.state === 'Closed';
      }
      return true;
    });
  });
}
