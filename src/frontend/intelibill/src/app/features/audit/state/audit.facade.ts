import { Injectable, computed, inject } from '@angular/core';
import { Store } from '@ngrx/store';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { AuditActions } from './audit.actions';
import type { AuditFilters } from './audit.models';
import { auditFeature } from './audit.reducer';

@Injectable()
export class AuditFacade {
  private readonly store = inject(Store);
  private readonly context = inject(ShopContextService);

  readonly filters = this.store.selectSignal(auditFeature.selectFilters);
  readonly items = this.store.selectSignal(auditFeature.selectItems);
  readonly nextCursor = this.store.selectSignal(auditFeature.selectNextCursor);
  readonly searchWindowDays = this.store.selectSignal(auditFeature.selectSearchWindowDays);
  readonly loading = this.store.selectSignal(auditFeature.selectLoading);
  readonly loadingMore = this.store.selectSignal(auditFeature.selectLoadingMore);
  readonly errorKey = this.store.selectSignal(auditFeature.selectErrorKey);
  readonly windowExceeded = this.store.selectSignal(auditFeature.selectWindowExceeded);
  readonly actors = this.store.selectSignal(auditFeature.selectActors);
  readonly selectedEventId = this.store.selectSignal(auditFeature.selectSelectedEventId);

  readonly selectedEvent = computed(() => {
    const id = this.selectedEventId();
    if (!id) {
      return null;
    }
    return this.items().find((event) => event.id === id) ?? null;
  });

  readonly actorNameMap = computed<ReadonlyMap<string, string>>(() => {
    const map = new Map<string, string>();
    for (const actor of this.actors()) {
      map.set(actor.userId, actor.displayName);
    }
    return map;
  });

  loadEvents(filters: AuditFilters): void {
    const scope = this.context.scope();
    if (!scope?.shopId) {
      return;
    }
    this.store.dispatch(
      AuditActions.loadEvents({
        requestId: crypto.randomUUID(),
        scope,
        filters,
        append: false,
      }),
    );
  }

  loadMore(): void {
    const scope = this.context.scope();
    const cursor = this.nextCursor();
    if (!scope?.shopId || !cursor || this.loading() || this.loadingMore()) {
      return;
    }
    this.store.dispatch(
      AuditActions.loadEvents({
        requestId: crypto.randomUUID(),
        scope,
        filters: this.filters(),
        cursor,
        append: true,
      }),
    );
  }

  loadActors(): void {
    const scope = this.context.scope();
    if (!scope?.shopId) {
      return;
    }
    this.store.dispatch(
      AuditActions.loadActors({
        requestId: crypto.randomUUID(),
        scope,
      }),
    );
  }

  selectEvent(eventId: string | null): void {
    this.store.dispatch(AuditActions.selectEvent({ eventId }));
  }

  clearError(): void {
    this.store.dispatch(AuditActions.clearError());
  }
}
