import { NgTemplateOutlet, TitleCasePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbKbdComponent, IbShortcutRegistryService } from '@intelibill/ui';
import { LucideArrowLeft } from '@lucide/angular';
import type { Subscription } from 'rxjs';
import { AdminSessionService } from '../auth/admin-session.service';
import {
  AdminAuditApi,
  type AuditFilters,
  type AuditPage,
  auditActions,
  identityAuditCapability,
} from './admin-audit-api.service';

@Component({
  selector: 'adm-audit-page',
  imports: [IbButtonDirective, IbKbdComponent, LucideArrowLeft, NgTemplateOutlet, TitleCasePipe, RouterLink],
  templateUrl: './audit-page.component.html',
  styleUrls: ['../form-page.css', './audit-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditPageComponent {
  private readonly api = inject(AdminAuditApi);
  private readonly session = inject(AdminSessionService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroy = inject(DestroyRef);
  private readonly actionSelect = viewChild<ElementRef<HTMLSelectElement>>('action');
  private readonly serverDenied = signal(false);
  private filters: AuditFilters = { pageSize: 25 };
  private cursors: (string | null)[] = [null];
  private request?: Subscription;
  private requestVersion = 0;

  protected readonly mayRead = computed(
    () =>
      this.session.state() === 'authenticated' &&
      this.session.capabilities().includes(identityAuditCapability) &&
      !this.serverDenied(),
  );
  protected readonly notice = this.session.notice;
  protected readonly actions = Object.entries(auditActions);
  protected readonly actionTitles = auditActions;
  protected readonly utcTime = (instant: string) => instant.replace('T', ' ').replace(/(?:\+00:00|Z)$/, ' UTC');
  protected readonly page = signal<AuditPage | null>(null);
  protected readonly pageIndex = signal(0);
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  constructor() {
    effect(() => {
      const allowed = this.mayRead();
      untracked(() => {
        if (allowed) this.load(0);
        else this.clear();
      });
    });
    this.shortcuts.registerMany(
      [
        {
          id: 'audit-focus-filter',
          keys: '/',
          displayKeys: ['/'],
          label: 'Filter audit action',
          group: 'Audit history',
          run: () => this.actionSelect()?.nativeElement.focus(),
        },
        {
          id: 'audit-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: 'Refresh audit history',
          group: 'Audit history',
          run: () => this.retry(),
        },
      ],
      this.destroy,
    );
    this.destroy.onDestroy(() => this.cancel());
  }

  protected apply(event: Event, action: string, from: string, to: string, pageSize: string): void {
    event.preventDefault();
    this.filters = { action, fromUtc: utc(from), toUtc: utc(to), pageSize: Number(pageSize) };
    this.cursors = [null];
    this.load(0);
  }

  protected next(): void {
    const cursor = this.page()?.nextCursor;
    if (!cursor) return;
    const index = this.pageIndex() + 1;
    this.cursors[index] = cursor;
    this.load(index);
  }

  protected previous(): void {
    if (this.pageIndex() > 0) this.load(this.pageIndex() - 1);
  }

  protected retry(): void {
    if (this.mayRead()) this.load(this.pageIndex());
    else this.session.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }

  private load(index: number): void {
    if (!this.mayRead()) return;
    this.cancel();
    const version = this.requestVersion;
    this.page.set(null);
    this.error.set('');
    this.pageIndex.set(index);
    this.loading.set(true);
    this.request = this.api.read(this.filters, this.cursors[index]).subscribe({
      next: (page) => {
        if (version !== this.requestVersion || !this.mayRead()) return;
        this.page.set(page);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        if (version !== this.requestVersion || !this.mayRead()) return;
        this.loading.set(false);
        if (error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)) {
          this.serverDenied.set(true);
        } else {
          this.error.set(
            error instanceof HttpErrorResponse && error.status === 400
              ? 'Check your filters and apply them again.'
              : 'Audit history could not be loaded.',
          );
        }
      },
    });
  }

  private clear(): void {
    this.cancel();
    this.filters = { pageSize: 25 };
    this.cursors = [null];
    this.page.set(null);
    this.pageIndex.set(0);
    this.loading.set(false);
    this.error.set('');
  }

  private cancel(): void {
    this.requestVersion++;
    this.request?.unsubscribe();
    this.request = undefined;
  }
}

function utc(value: string): string | undefined {
  if (!value) return undefined;
  return (value.length === 16 ? value + ':00' : value) + 'Z';
}
