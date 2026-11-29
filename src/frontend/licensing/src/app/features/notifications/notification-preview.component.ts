import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { SESSION_PORT } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { ADMIN_NOTIFICATION_LANGUAGES, injectAdminLanguage } from '../../core/i18n/admin-languages';
import {
  NotificationPreviewApi,
  type ProviderNotificationItem,
  formatIstNoticeInstant,
  formatUtcExact,
  notificationReaders,
  suppressionReasons,
} from './notification-preview-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session';

/**
 * Read-only preview of persisted scheduled licence notification jobs for one billing account.
 * Never writes or claims delivery. Enforces one strictly ordered request sequence per view so
 * older commercial responses can never overwrite newer redacted or denied responses.
 */
@Component({
  selector: 'adm-notification-preview',
  standalone: true,
  imports: [IbButtonDirective, LucideRefreshCw, TranslocoPipe],
  templateUrl: './notification-preview.component.html',
  styleUrl: './notification-preview.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:focus)': 'revalidate()',
    '(document:visibilitychange)': 'revalidate()',
  },
})
export class NotificationPreviewComponent {
  readonly account = input.required<string>();

  private readonly api = inject(NotificationPreviewApi);
  private readonly session = inject(SESSION_PORT);
  private readonly transloco = inject(TranslocoService);

  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly activeLanguage = injectAdminLanguage();

  protected readonly mayRead = computed(
    () =>
      this.session.state() === 'authenticated' &&
      this.session.capabilities().some((grant) => (notificationReaders as readonly string[]).includes(grant)),
  );
  protected readonly mayInspectEmail = computed(() =>
    this.mayRead() && this.session.capabilities().some(grant => grant === 'billing' || grant === 'licensing-manager'),
  );

  protected suppressionKey(code: string | null | undefined): string {
    const known = suppressionReasons.find(reason => reason === code);
    return 'notifications.email.reasons.' + (known ?? 'unknown');
  }

  protected localCapture(value: string | null): string | null {
    if (!value || !URL.canParse(value)) return null;
    const url = new URL(value);
    const local = ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname);
    const query = url.searchParams.get('q') ?? '';
    return local && ['http:', 'https:'].includes(url.protocol) && !url.username && !url.password && !url.hash &&
      url.pathname === '/search' && url.searchParams.size === 1 && /^message-id:[0-9a-f]{32}@notices\.intelibill\.invalid$/.test(query)
      ? url.href : null;
  }

  protected readonly capabilityKey = computed(() =>
    [...this.session.capabilities()].sort().join(','),
  );

  protected readonly items = signal<readonly ProviderNotificationItem[]>([]);
  protected readonly evaluatedAt = signal<string | null>(null);
  protected readonly commercialIncluded = signal(false);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly loadingMore = signal(false);

  private requestSeq = 0;
  private inFlight = false;

  constructor() {
    effect(() => {
      const account = this.account().trim().toLowerCase();
      const allowed = this.mayRead();
      this.capabilityKey();
      untracked(() => this.resetAndLoad(account, allowed));
    });

    inject(DestroyRef).onDestroy(() => {
      this.requestSeq++;
    });
  }

  protected refresh(): void {
    const account = this.account().trim().toLowerCase();
    if (!account || !this.mayRead()) {
      return;
    }

    this.resetAndLoad(account, true);
  }

  protected loadMore(): void {
    const cursor = this.nextCursor();
    const account = this.account().trim().toLowerCase();
    if (!cursor || !account || !this.mayRead() || this.loadingMore() || this.inFlight) {
      return;
    }

    const seq = ++this.requestSeq;
    void this.fetchPage(account, cursor, seq, true, this.commercialIncluded());
  }

  protected revalidate(): void {
    if (document.visibilityState !== 'visible') {
      return;
    }

    const account = this.account().trim().toLowerCase();
    if (account && this.mayRead()) {
      // Advance sequence so any older in-flight commercial read or pagination is superseded.
      const seq = ++this.requestSeq;
      this.loadingMore.set(false);
      void this.fetchPage(account, null, seq, false, null);
    }
  }

  protected onLanguageChange(event: Event): void {
    const lang = (event.target as HTMLSelectElement).value;
    this.transloco.setActiveLang(lang);
  }

  protected utc(value: string | null): string {
    return formatUtcExact(value, this.activeLanguage()) ?? '';
  }

  protected ist(value: string | null): string {
    return formatIstNoticeInstant(value, this.activeLanguage()) ?? '';
  }

  protected money(paise: number | null, currency: string | null): string {
    if (paise === null) {
      return '';
    }

    return new Intl.NumberFormat(this.activeLanguage(), {
      style: 'currency',
      currency: currency || 'INR',
    }).format(paise / 100);
  }

  protected purposeKey(value: string): string {
    return `notifications.purposes.${value}`;
  }

  protected thresholdKey(value: string): string {
    return `notifications.thresholds.${value}`;
  }

  protected audienceKey(value: string): string {
    return `notifications.audiences.${value}`;
  }

  protected channelKey(value: string): string {
    return `notifications.channels.${value}`;
  }

  protected guidanceKey(value: string): string {
    return `notifications.guidance.${value}`;
  }

  private resetAndLoad(account: string, allowed: boolean): void {
    const seq = ++this.requestSeq;
    this.inFlight = false;
    this.clearData();
    this.outcome.set(allowed && account ? 'loading' : 'idle');

    if (allowed && account) {
      void this.fetchPage(account, null, seq, false, null);
    }
  }

  private clearData(): void {
    this.items.set([]);
    this.evaluatedAt.set(null);
    this.commercialIncluded.set(false);
    this.nextCursor.set(null);
    this.loadingMore.set(false);
  }

  private async fetchPage(
    account: string,
    after: string | null,
    seq: number,
    append: boolean,
    expectedCommercial: boolean | null,
  ): Promise<void> {
    this.inFlight = true;
    if (append) {
      this.loadingMore.set(true);
    } else if (this.items().length === 0) {
      this.outcome.set('loading');
    }

    try {
      const page = await firstValueFrom(this.api.read(account, after));
      if (seq !== this.requestSeq || page.accountId.toLowerCase() !== account) {
        return;
      }

      // If server visibility changed mid-pagination, drop all prior rows and reload page 1 cleanly.
      if (append && expectedCommercial !== null && page.commercialIncluded !== expectedCommercial) {
        this.clearData();
        this.outcome.set('loading');
        const freshSeq = ++this.requestSeq;
        void this.fetchPage(account, null, freshSeq, false, null);
        return;
      }

      this.evaluatedAt.set(page.evaluatedAt);
      this.commercialIncluded.set(page.commercialIncluded);
      this.nextCursor.set(page.nextCursor);
      this.items.set(append ? [...this.items(), ...page.items] : page.items);
      this.outcome.set('idle');
    } catch (error: unknown) {
      if (seq !== this.requestSeq) {
        return;
      }

      const code = error instanceof HttpErrorResponse ? error.status : 0;
      this.clearData();
      this.outcome.set(
        code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing' : 'unavailable',
      );
    } finally {
      if (seq === this.requestSeq) {
        this.inFlight = false;
        this.loadingMore.set(false);
      }
    }
  }
}
