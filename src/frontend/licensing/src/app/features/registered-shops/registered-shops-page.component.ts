import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, linkedSignal } from '@angular/core';
import { IbRecordPickerComponent, type IbRecordChoice } from '@intelibill/ui';
import { TranslocoDirective } from '@jsverse/transloco';
import { catchError, map, switchMap, throwError } from 'rxjs';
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
  protected readonly scope = computed(() => this.session.state() === 'authenticated'
    && this.session.capabilities().includes('shop-registrations.read') ? this.session.sessionId() : null);
  protected readonly selected = linkedSignal<string | null, RegisteredChoice | null>({
    source: this.scope, computation: () => null,
  });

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
        if (error instanceof HttpErrorResponse && [401, 403].includes(error.status)) this.selected.set(null);
        return throwError(() => error);
      }),
    );
  };
}
