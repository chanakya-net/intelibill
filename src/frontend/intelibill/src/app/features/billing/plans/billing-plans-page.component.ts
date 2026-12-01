import { NgTemplateOutlet } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowLeft, LucideArrowRight, LucideRefreshCw } from '@lucide/angular';
import { catchError, distinctUntilChanged, finalize, firstValueFrom, from, map, of, startWith, Subject, switchMap } from 'rxjs';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { readVisibleBillingPages } from '../services/visible-billing-pages';
import { BillingPlansService, type PublishedPlan, type PublishedPlanVersion } from './billing-plans.service';

type VersionSelection =
  | { status: 'catalogue' | 'loading' | 'missing' | 'unavailable' }
  | { status: 'ready'; version: PublishedPlanVersion };

const versionIdPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

@Component({
  selector: 'app-billing-plans-page',
  standalone: true,
  imports: [
    NgTemplateOutlet,
    RouterLink,
    TranslocoPipe,
    LocaleMoneyPipe,
    PageSkeletonComponent,
    IbButtonDirective,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideArrowRight,
    LucideRefreshCw,
  ],
  templateUrl: './billing-plans-page.component.html',
  styleUrls: ['../_billing-shared.scss', './billing-plans-page.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingPlansPageComponent {
  private readonly api = inject(BillingPlansService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);

  private readonly versionRefresh = new Subject<false>();
  protected readonly plans = signal<readonly PublishedPlan[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly unavailable = signal(false);

  protected readonly selection = toSignal(
    this.route.queryParamMap.pipe(
      map(params => params.get('version')),
      distinctUntilChanged(),
      switchMap(versionId => this.versionRefresh.pipe(
        startWith(true),
        switchMap(showLoading => this.select(versionId, showLoading)),
      )),
    ),
    { initialValue: { status: 'catalogue' } as VersionSelection },
  );

  constructor() {
    watchBillingChanges(() => null, ({ catalogue }) => {
      if (!catalogue) return;
      if (this.selection().status === 'catalogue') this.load(null, this.plans().length);
      else this.versionRefresh.next(false);
    }, { blocked: this.loading });
    this.shortcuts.registerMany(
      [
        {
          id: 'billing-plans-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.transloco.translate('billing.reload'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => this.selection().status === 'catalogue' && !this.loading(),
          run: () => this.load(null),
        },
      ],
      this.destroy,
    );
  }

  private select(versionId: string | null, showLoading: boolean) {
    if (versionId === null) {
      this.load(null);
      return of<VersionSelection>({ status: 'catalogue' });
    }
    if (!versionIdPattern.test(versionId)) {
      return of<VersionSelection>({ status: 'missing' });
    }
    const version = this.api.version(versionId).pipe(
      map((terms): VersionSelection => ({ status: 'ready', version: terms })),
      catchError((error: HttpErrorResponse) =>
        of<VersionSelection>({ status: error.status === 404 ? 'missing' : 'unavailable' }),
      ),
    );
    return showLoading ? version.pipe(startWith<VersionSelection>({ status: 'loading' })) : version;
  }

  protected load(after: string | null, minimum = 0) {
    if (this.loading()) return;
    this.loading.set(true);
    this.unavailable.set(false);
    const read = (cursor: string | null) => this.api.list(cursor).pipe(
      map(page => ({ items: page.items, next: page.nextCursor })),
      takeUntilDestroyed(this.destroy),
    );
    const pages = minimum
      ? from(readVisibleBillingPages(after, minimum, cursor => firstValueFrom(read(cursor)), () => !this.destroy.destroyed))
      : read(after);
    pages.pipe(
      takeUntilDestroyed(this.destroy),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: page => {
        this.plans.update(current => after ? [...current, ...page.items] : page.items);
        this.nextCursor.set(page.next);
      },
      error: () => this.unavailable.set(true),
    });
  }

  protected rupees(paise: number | null) {
    return paise === null ? null : paise / 100;
  }
}
