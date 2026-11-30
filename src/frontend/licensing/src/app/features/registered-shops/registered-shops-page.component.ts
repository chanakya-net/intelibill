import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { IbRecordPickerComponent, type IbRecordChoice } from '@intelibill/ui';
import { TranslocoDirective } from '@jsverse/transloco';
import { catchError, firstValueFrom, map, switchMap, throwError } from 'rxjs';
import { connectAdminLive } from '../../core/live/admin-live';
import { AdminSessionService } from '../auth/admin-session.service';

interface RegisteredShop {
  shopId: string;
  name: string;
  city: string;
  shopReference: string;
}

interface RegisteredChoice extends IbRecordChoice {
  shop: RegisteredShop;
}

function isRegisteredChoice(choice: IbRecordChoice | null): choice is RegisteredChoice {
  return choice !== null && 'shop' in choice;
}

@Component({
  selector: 'app-registered-shops-page',
  imports: [IbRecordPickerComponent, TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './registered-shops-page.component.html',
})
export class RegisteredShopsPageComponent {
  private readonly http = inject(HttpClient);
  private readonly session = inject(AdminSessionService);
  private readonly deniedSession = signal<string | null>(null);
  protected readonly scope = computed(() => this.session.state() === 'authenticated'
    && this.session.sessionId() !== this.deniedSession() && this.session.capabilities().includes('shop-registrations.read') ? this.session.sessionId() : null);
  protected readonly selected = linkedSignal<string | null, RegisteredChoice | null>({
    source: this.scope, computation: () => null,
  });

  protected readonly refreshVersion = signal(0);

  constructor() {
    effect(cleanup => {
      const id = this.scope();
      if (!id) return;
      cleanup(connectAdminLive('/api/admin/live/registered-shops', id, () => void this.changed(id), loss => {
        if (this.scope() !== id) return;
        if (loss === 'session') this.session.settle('ended');
        else this.deniedSession.set(id);
      }));
    });
  }

  private async changed(session: string): Promise<void> {
    if (this.scope() !== session) return;
    this.refreshVersion.update(n => n + 1);
    const version = this.refreshVersion();
    const selected = this.selected();
    if (!selected) return;
    try {
      const page = await firstValueFrom(this.load(selected.shop.shopReference, null));
      if (version === this.refreshVersion() && this.scope() === session && this.selected()?.id === selected.id)
        this.selected.set(page.items.find(row => row.id === selected.id) ?? null);
    } catch {
      // A future catch-up retries this label. The HTTP read clears it immediately when authority ends.
    }
  }

  protected select(choice: IbRecordChoice | null) {
    this.selected.set(isRegisteredChoice(choice) ? choice : null);
  }

  protected readonly load = (query: string, after: string | null) => {
    const session = this.scope();
    return this.http.get<{ requestToken: string }>('/api/admin/auth/sign-in/context').pipe(
      switchMap(({ requestToken }) => this.http.post<{ items: RegisteredShop[]; nextCursor: string | null }>(
        '/api/admin/lookups/registered-shops', { query, after },
        { headers: { 'X-Admin-CSRF': requestToken, 'X-Admin-Session': session ?? '' } },
      )),
      map(page => ({
        items: page.items.map(row => ({ shop: row, id: row.shopId, label: [row.name, row.city, row.shopReference].join(' · ') })),
        nextCursor: page.nextCursor,
      })),
      catchError((error: unknown) => {
        if (this.scope() === session && error instanceof HttpErrorResponse && [401, 403].includes(error.status)) {
          this.selected.set(null);
          if (error.status === 401) this.session.settle('ended');
          else this.deniedSession.set(session);
        }
        return throwError(() => error);
      }),
    );
  };
}
