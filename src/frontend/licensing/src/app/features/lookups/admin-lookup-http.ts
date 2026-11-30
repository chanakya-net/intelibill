import { HttpClient } from '@angular/common/http';
import { Injectable, Injector, inject } from '@angular/core';
import { defer, switchMap } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class AdminLookupHttp {
  private readonly injector = inject(Injector);

  read<T>(path: string, criteria: object, session: string) {
    return defer(() => {
      const http = this.injector.get(HttpClient);
      return http.get<{ requestToken: string }>('/api/admin/auth/sign-in/context').pipe(
        switchMap(({ requestToken }) => http.post<T>(path, criteria, {
          headers: { 'X-Admin-Session': session, 'X-Admin-CSRF': requestToken },
        })),
      );
    });
  }
}
