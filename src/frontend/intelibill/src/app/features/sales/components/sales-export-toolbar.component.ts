import { CommonModule, DOCUMENT } from '@angular/common';
import { HttpErrorResponse, HttpResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideChevronDown, LucideDownload } from '@lucide/angular';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';
import { startWith } from 'rxjs';

import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import {
  SalesExportFormat,
  SalesExportParams,
  SalesExportService,
} from '../services/sales-export.service';

export interface SalesExportMenuItem {
  readonly id: string;
  readonly label: string;
  readonly hint?: string;
  readonly disabled: boolean;
  readonly automationId: string;
  readonly command: () => void;
}

let exportMenuSequence = 0;

@Component({
  selector: 'app-sales-export-toolbar',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    CommonModule,
    IbButtonDirective,
    LucideChevronDown,
    LucideDownload,
    TranslocoPipe,
  ],
  templateUrl: './sales-export-toolbar.component.html',
  styleUrl: './sales-export-toolbar.component.scss',
})
export class SalesExportToolbarComponent {
  private readonly exportService = inject(SalesExportService);
  private readonly translocoService = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);
  private readonly activeLang = toSignal(
    this.translocoService.langChanges$.pipe(startWith(this.translocoService.getActiveLang())),
    { initialValue: this.translocoService.getActiveLang() },
  );

  private readonly exportTrigger = viewChild<ElementRef<HTMLButtonElement>>('exportTrigger');

  readonly menuId = `sales-export-menu-${++exportMenuSequence}`;
  readonly startDate = input<Date>(this.getDefaultStartDate());
  readonly endDate = input<Date>(this.getDefaultEndDate());
  readonly level = input<SalesExportParams['level']>('summary');
  readonly isExporting = signal(false);
  readonly exportError = signal('');
  readonly menuOpen = signal(false);

  readonly exportMenuItems = computed<readonly SalesExportMenuItem[]>(() => {
    this.activeLang();
    const exporting = this.isExporting();

    return [
      {
        id: 'xlsx',
        label: this.translocoService.translate('sales.export.format.excel'),
        disabled: exporting,
        automationId: 'xlsx',
        command: () => this.exportToExcel(),
      },
      {
        id: 'pdf',
        label: this.translocoService.translate('sales.export.format.pdf'),
        disabled: exporting,
        automationId: 'pdf',
        command: () => this.exportToPdf(),
      },
      {
        id: 'tallyXml',
        label: this.translocoService.translate('sales.export.format.tally'),
        hint: this.translocoService.translate('sales.export.format.tallyHint'),
        disabled: exporting,
        automationId: 'tallyXml',
        command: () => this.exportToTally(),
      },
    ];
  });

  toggleMenu(): void {
    if (this.isExporting()) {
      return;
    }
    this.menuOpen.update((open) => !open);
  }

  onMenuStateChanged(state: 'open' | 'closed'): void {
    const open = state === 'open';
    if (this.menuOpen() !== open) {
      this.menuOpen.set(open);
    }
  }

  onMenuClosed(): void {
    if (this.menuOpen()) {
      this.menuOpen.set(false);
    }
  }

  selectMenuItem(item: SalesExportMenuItem): void {
    if (item.disabled) {
      return;
    }
    this.menuOpen.set(false);
    item.command();
  }

  onMenuKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      this.menuOpen.set(false);
      this.exportTrigger()?.nativeElement.focus();
      return;
    }

    if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') {
      return;
    }

    const menuElement = event.currentTarget as HTMLElement | null;
    const items = [
      ...(menuElement?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]:not(:disabled)') ?? []),
    ];
    if (items.length === 0) {
      return;
    }
    event.preventDefault();
    const currentIndex = items.indexOf(this.document.activeElement as HTMLButtonElement);
    const delta = event.key === 'ArrowDown' ? 1 : -1;
    const nextIndex =
      currentIndex < 0 ? 0 : (currentIndex + delta + items.length) % items.length;
    items[nextIndex]?.focus();
  }

  exportToExcel(): void {
    this.export('xlsx');
  }

  exportToPdf(): void {
    this.export('pdf');
  }

  exportToTally(): void {
    this.export('tallyXml');
  }

  private export(format: SalesExportFormat): void {
    if (!this.validateDateRange()) {
      return;
    }

    this.menuOpen.set(false);
    this.exportError.set('');
    this.isExporting.set(true);

    const params: SalesExportParams = {
      format,
      level: this.level(),
      startDate: formatLocalIsoDate(this.startDate()),
      endDate: formatLocalIsoDate(this.endDate()),
    };

    this.exportService
      .exportSales(params)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.isExporting.set(false);
          this.saveExportResponse(response);
        },
        error: (error: unknown) => {
          this.isExporting.set(false);
          this.exportError.set(this.extractExportError(error));
        },
      });
  }

  private saveExportResponse(response: HttpResponse<Blob>): void {
    const filename = this.exportService.extractFilename(response);
    const blob = response.body;

    if (!blob) {
      this.exportError.set(this.translocoService.translate('sales.export.error.unexpected'));
      return;
    }

    this.exportService.triggerDownload(blob, filename);
  }

  private validateDateRange(): boolean {
    const start = this.startDate();
    const end = this.endDate();

    if (!start || !end) {
      this.exportError.set(this.translocoService.translate('sales.export.validation.dateRequired'));
      return false;
    }

    if (start > end) {
      this.exportError.set(
        this.translocoService.translate('sales.export.validation.invalidDateRange'),
      );
      return false;
    }

    return true;
  }

  private extractExportError(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      const responseError = error.error;

      if (typeof responseError === 'string' && responseError.trim().length > 0) {
        return responseError;
      }

      if (
        responseError !== null &&
        typeof responseError === 'object' &&
        'message' in responseError &&
        typeof (responseError as { message?: unknown }).message === 'string'
      ) {
        return (responseError as { message: string }).message;
      }

      if (error.message) {
        return error.message;
      }
    }

    return this.translocoService.translate('sales.export.error.unexpected');
  }

  private getDefaultStartDate(referenceDate = new Date()): Date {
    const date = new Date(referenceDate);
    date.setDate(date.getDate() - 30);
    return date;
  }

  private getDefaultEndDate(referenceDate = new Date()): Date {
    return new Date(referenceDate);
  }
}
