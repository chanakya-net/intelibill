import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbSearchDebounce, IbButtonDirective, IbRecordPickerComponent, type IbRecordChoice } from '@intelibill/ui';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideArrowRight, LucideSearch } from '@lucide/angular';
import { catchError, firstValueFrom, map, of, switchMap, throwError, type Subscription } from 'rxjs';
import { ADMIN_LIVE_TRANSPORT } from '../../core/live/admin-live-transport';
import { WorkspaceHeaderComponent } from '../../core/ui/workspace-header.component';
import { AdminSessionService } from '../auth/admin-session.service';

export interface RegisteredShop {
  readonly shopId: string;
  readonly name: string;
  readonly city: string;
  readonly shopReference: string;
}

interface RegisteredChoice extends IbRecordChoice {
  readonly shop: RegisteredShop;
}

function isRegisteredChoice(choice: IbRecordChoice | null): choice is RegisteredChoice {
  return choice !== null && 'shop' in choice;
}

function toChoice(row: RegisteredShop): RegisteredChoice {
  return { shop: row, id: row.shopId, label: [row.name, row.city, row.shopReference].join(' · ') };
}

@Component({
  selector: 'adm-registered-shops-page',
  imports: [
    WorkspaceHeaderComponent,
    IbRecordPickerComponent,
    IbButtonDirective,
    LucideArrowRight,
    LucideSearch,
    RouterLink,
    TranslocoDirective,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './registered-shops-page.component.html',
  styleUrl: './registered-shops-page.component.css',
})
export class RegisteredShopsPageComponent {
  private readonly http = inject(HttpClient);
  private readonly session = inject(AdminSessionService);
  private readonly connectLive = inject(ADMIN_LIVE_TRANSPORT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly deniedSession = signal<string | null>(null);

  protected readonly scope = computed(() =>
    this.session.state() === 'authenticated'
    && this.session.sessionId() !== this.deniedSession()
    && this.session.capabilities().includes('shop-registrations.read')
      ? this.session.sessionId()
      : null,
  );
  protected readonly selected = linkedSignal<string | null, RegisteredChoice | null>({
    source: this.scope,
    computation: () => null,
  });
  protected readonly searchQuery = signal('');
  protected readonly rows = signal<readonly RegisteredShop[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly unavailable = signal(false);
  protected readonly refreshVersion = signal(0);

  private readonly search = new IbSearchDebounce();
  private listRequest?: Subscription;
  private generation = 0;

  constructor() {
    effect((cleanup) => {
      const id = this.scope();
      if (!id) {
        return;
      }
      cleanup(
        this.connectLive(
          '/api/admin/live/registered-shops',
          id,
          () => void this.changed(id),
          (loss) => {
            if (this.scope() !== id) {
              return;
            }
            if (loss === 'session') {
              this.session.settle('ended');
            } else {
              this.deniedSession.set(id);
            }
          },
        ),
      );
    });
    effect(() => {
      const id = this.scope();
      const query = untracked(this.searchQuery);
      this.search.cancel();
      this.refreshVersion();
      untracked(() => {
        if (!id) {
          this.clearList();
          return;
        }
        this.fetchDirectory(id, query, null, false);
      });
    });
    this.destroyRef.onDestroy(() => {
      this.listRequest?.unsubscribe();
      this.generation++;
    });
  }

  protected onSearch(event: Event): void {
    const query = (event.target as HTMLInputElement).value;
    this.searchQuery.set(query);
    this.clearList();
    if (!this.scope()) {
      this.search.cancel();
      return;
    }
    this.loading.set(true);
    this.search.schedule(query, () => this.retryDirectory());
  }

  protected select(choice: IbRecordChoice | null): void {
    this.selected.set(isRegisteredChoice(choice) ? choice : null);
  }

  protected selectShop(shop: RegisteredShop): void {
    this.selected.set(toChoice(shop));
  }

  protected loadMore(): void {
    const id = this.scope();
    const after = this.nextCursor();
    if (!id || !after || this.loading()) {
      return;
    }
    this.fetchDirectory(id, this.searchQuery(), after, true);
  }

  protected retryDirectory(): void {
    const id = this.scope();
    if (!id) {
      this.clearList();
      return;
    }
    this.fetchDirectory(id, this.searchQuery(), null, false);
  }

  protected readonly load = (query: string, after: string | null) => {
    const session = this.scope();
    return this.http.get<{ requestToken: string }>('/api/admin/auth/sign-in/context').pipe(
      switchMap(({ requestToken }) =>
        this.http.post<{ items: RegisteredShop[]; nextCursor: string | null }>(
          '/api/admin/lookups/registered-shops',
          { query, after },
          { headers: { 'X-Admin-CSRF': requestToken, 'X-Admin-Session': session ?? '' } },
        ),
      ),
      map((page) => ({
        items: page.items.map(toChoice),
        nextCursor: page.nextCursor,
      })),
      catchError((error: unknown) => {
        if (this.scope() === session && error instanceof HttpErrorResponse && [401, 403].includes(error.status)) {
          this.selected.set(null);
          if (error.status === 401) {
            this.session.settle('ended');
          } else {
            this.deniedSession.set(session);
          }
        }
        return throwError(() => error);
      }),
    );
  };

  private async changed(session: string): Promise<void> {
    if (this.scope() !== session) {
      return;
    }
    this.refreshVersion.update((n) => n + 1);
    const version = this.refreshVersion();
    const selected = this.selected();
    if (!selected) {
      return;
    }
    try {
      const page = await firstValueFrom(this.load(selected.shop.shopReference, null));
      if (version === this.refreshVersion() && this.scope() === session && this.selected()?.id === selected.id) {
        this.selected.set(page.items.find((row) => row.id === selected.id) ?? null);
      }
    } catch {
      // A future catch-up retries this label. The HTTP read clears it immediately when authority ends.
    }
  }

  private fetchDirectory(session: string, query: string, after: string | null, append: boolean): void {
    this.listRequest?.unsubscribe();
    const generation = ++this.generation;
    this.loading.set(true);
    this.unavailable.set(false);
    this.listRequest = this.load(query.trim(), after)
      .pipe(
        catchError(() => {
          if (generation === this.generation && this.scope() === session) {
            this.unavailable.set(true);
          }
          return of<{ items: RegisteredChoice[]; nextCursor: string | null } | null>(null);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) => {
        if (generation !== this.generation || this.scope() !== session) {
          return;
        }
        this.loading.set(false);
        if (!page) {
          return;
        }
        const items = page.items.map((entry) => entry.shop);
        this.rows.set(append ? [...this.rows(), ...items] : items);
        this.nextCursor.set(page.nextCursor);
      });
  }

  private clearList(): void {
    this.listRequest?.unsubscribe();
    this.generation++;
    this.rows.set([]);
    this.nextCursor.set(null);
    this.loading.set(false);
    this.unavailable.set(false);
  }
}
