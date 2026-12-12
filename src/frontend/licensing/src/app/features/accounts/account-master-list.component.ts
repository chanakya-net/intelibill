import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { IbSearchDebounce, IbButtonDirective, IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSearch } from '@lucide/angular';
import { catchError, of, type Subscription } from 'rxjs';
import { injectFinanceUpdates } from '../../core/live/admin-finance-live';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminLookupHttp } from '../lookups/admin-lookup-http';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';

export interface AccountDirectoryRow {
  readonly id: string;
  readonly name: string;
  readonly reference: string | null;
}

interface AccountLookupPage {
  readonly items: readonly AccountDirectoryRow[];
  readonly nextCursor: string | null;
}

/**
 * Left Master Pane for the Accounts Option 2 Split Master-Detail workbench.
 * Combines a live searchable billing account list with the standard record picker and lookup submit form.
 */
@Component({
  selector: 'adm-account-master-list',
  imports: [AdminRecordPickerComponent, IbButtonDirective, IbKbdComponent, LucideSearch, TranslocoPipe],
  templateUrl: './account-master-list.component.html',
  styleUrl: './account-master-list.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountMasterListComponent {
  private readonly lookupHttp = inject(AdminLookupHttp, { optional: true });
  private readonly httpClient = inject(HttpClient, { optional: true });
  private readonly session = inject(AdminSessionService, { optional: true });
  private readonly destroyRef = inject(DestroyRef);
  private readonly finance = injectFinanceUpdates();
  private readonly picker = viewChild<AdminRecordPickerComponent>('accountInputEl');

  readonly purpose = input.required<string>();
  readonly accountId = input.required<string>();
  readonly selectedAccountId = input<string | null>(null);
  readonly loading = input(false);
  readonly readLabel = input.required<string>();

  readonly accountChanged = output<string>();
  readonly lookupSubmitted = output<Event>();
  readonly accountSelected = output<AccountDirectoryRow>();

  protected readonly searchQuery = signal('');
  protected readonly rows = signal<readonly AccountDirectoryRow[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly listLoading = signal(false);
  protected readonly listUnavailable = signal(false);
  protected readonly hasBackend = computed(() => !!this.lookupHttp && !!this.httpClient);

  private readonly search = new IbSearchDebounce();
  private listRequest?: Subscription;
  private generation = 0;

  constructor() {
    effect(() => {
      const sessionId = this.session?.sessionId();
      const adminId = this.session?.adminId();
      const purpose = this.purpose();
      this.session?.capabilities();
      const query = untracked(this.searchQuery);
      this.search.cancel();
      void this.finance().version;
      untracked(() => {
        if (!sessionId || !adminId || !this.hasBackend()) {
          this.clearList();
          return;
        }
        this.fetchPage(sessionId, purpose, query, null, false);
      });
    });
    this.destroyRef.onDestroy(() => {
      this.listRequest?.unsubscribe();
      this.generation++;
    });
  }

  focusPicker(): void {
    this.picker()?.focus();
  }

  protected onFilterInput(event: Event): void {
    const query = (event.target as HTMLInputElement).value;
    this.searchQuery.set(query);
    this.clearList();
    if (!this.session?.sessionId() || !this.session.adminId() || !this.hasBackend()) {
      this.search.cancel();
      return;
    }
    this.listLoading.set(true);
    this.search.schedule(query, () => this.retryList());
  }

  protected loadMore(): void {
    const sessionId = this.session?.sessionId();
    const after = this.nextCursor();
    if (!sessionId || !after || this.listLoading()) {
      return;
    }
    this.fetchPage(sessionId, this.purpose(), this.searchQuery(), after, true);
  }

  protected selectRow(row: AccountDirectoryRow): void {
    this.accountSelected.emit(row);
  }

  protected retryList(): void {
    const sessionId = this.session?.sessionId();
    if (!sessionId || !this.session?.adminId() || !this.hasBackend()) {
      this.clearList();
      return;
    }
    this.fetchPage(sessionId, this.purpose(), this.searchQuery(), null, false);
  }

  private fetchPage(
    sessionId: string,
    purpose: string,
    query: string,
    after: string | null,
    append: boolean,
  ): void {
    if (!this.lookupHttp) {
      return;
    }
    this.listRequest?.unsubscribe();
    const generation = ++this.generation;
    this.listLoading.set(true);
    this.listUnavailable.set(false);
    this.listRequest = this.lookupHttp
      .read<AccountLookupPage>(
        '/api/admin/lookups/billing-accounts',
        { query: query.trim(), after, purpose },
        sessionId,
      )
      .pipe(
        catchError((error: unknown) => {
          if (generation === this.generation && error instanceof HttpErrorResponse) {
            this.listUnavailable.set(true);
          }
          return of<AccountLookupPage | null>(null);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) => {
        if (generation !== this.generation) {
          return;
        }
        this.listLoading.set(false);
        if (!page || !Array.isArray(page.items)) {
          return;
        }
        this.rows.set(append ? [...this.rows(), ...page.items] : page.items);
        this.nextCursor.set(page.nextCursor);
      });
  }

  private clearList(): void {
    this.listRequest?.unsubscribe();
    this.generation++;
    this.rows.set([]);
    this.nextCursor.set(null);
    this.listLoading.set(false);
    this.listUnavailable.set(false);
  }
}
