import { isPlatformBrowser } from '@angular/common';
import { computed, inject, Injectable, PLATFORM_ID } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Observable, of, shareReplay, switchMap } from 'rxjs';
import { AdminSessionService } from '../../features/auth/admin-session.service';
import { ADMIN_LIVE_TRANSPORT } from './admin-live-transport';

const initial = { version: 0, denied: false };

@Injectable({ providedIn: 'root' })
class AdminFinanceLive {
  private readonly session = inject(AdminSessionService);
  private readonly connect = inject(ADMIN_LIVE_TRANSPORT);
  private readonly browser = isPlatformBrowser(inject(PLATFORM_ID));
  private readonly sessionId = computed(() => this.session.adminId() && this.session.capabilities().includes('billing')
    ? this.session.sessionId() : null);

  // All open finance controls in a tab share a connection. Leaving the last view releases it.
  readonly updates = toObservable(this.sessionId).pipe(
    switchMap(session => {
      if (!this.browser || !session) return of(initial);
      return new Observable<typeof initial>(observer => {
        let version = 0;
        observer.next(initial);
        return this.connect('/api/admin/live/finance', session,
          () => observer.next({ version: ++version, denied: false }),
          () => observer.next({ version: ++version, denied: true }));
      });
    }),
    shareReplay({ bufferSize: 1, refCount: true }),
  );
}

export function injectFinanceUpdates() {
  return toSignal(inject(AdminFinanceLive).updates, { initialValue: initial });
}
