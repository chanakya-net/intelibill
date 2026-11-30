import {
  afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, Injector, input, output, signal, viewChild,
} from '@angular/core';
import type { OnChanges, SimpleChanges } from '@angular/core';
import { firstValueFrom, Subject, takeUntil } from 'rxjs';
import type { Observable } from 'rxjs';

export interface IbRecordChoice {
  readonly id: string;
  readonly label: string;
}

export interface IbRecordChoicePage {
  readonly items: readonly IbRecordChoice[];
  readonly nextCursor: string | null;
}

export interface IbRecordPickerLabels {
  readonly choose: string;
  readonly filter: string;
  readonly more: string;
  readonly empty: string;
  readonly retry: string;
  readonly clear: string;
}

@Component({
  selector: 'ib-record-picker',
  templateUrl: './ib-record-picker.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IbRecordPickerComponent implements OnChanges {
  readonly load = input.required<(query: string, after: string | null) => Observable<IbRecordChoicePage>>();
  readonly scope = input.required<string>();
  readonly labels = input.required<IbRecordPickerLabels>();
  readonly value = input<string | null>('');
  readonly valueLabel = input('');
  readonly disabled = input(false);
  readonly clearable = input(false);
  readonly resolveValue = input(false);
  readonly retainSelection = input(true);
  readonly refreshVersion = input(0);
  readonly controlId = input<string>();
  readonly resolved = output<IbRecordChoice | null>();
  readonly picked = output<IbRecordChoice | null>();

  protected readonly open = signal(false);
  protected readonly query = signal('');
  protected readonly rows = signal<readonly IbRecordChoice[]>([]);
  protected readonly selection = signal<IbRecordChoice | null>(null);
  protected readonly after = signal<string | null>(null);
  protected readonly pending = signal(false);
  protected readonly failed = signal(false);

  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly injector = inject(Injector);
  private readonly filterInput = viewChild<ElementRef<HTMLInputElement>>('filterBox');
  private loadedPages = 0;
  private readonly cancel = new Subject<void>();
  private generation = 0;
  private readonly cancelLabel = new Subject<void>();
  private labelGeneration = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.invalidate();
      this.invalidateLabel();
    });
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['scope'] || changes['load']) {
      this.close();
      this.selection.set(null);
    } else if (changes['disabled']) {
      this.close();
    }
    const refreshed = !!changes['refreshVersion'];
    if (refreshed && this.open() && !this.disabled()) void this.fetch(true);
    if (changes['value'] && this.selection()?.id !== this.value()) this.selection.set(null);
    const generation = this.invalidateLabel();
    const id = this.value();
    if (id && (!this.selection() || refreshed) && !this.valueLabel() && this.resolveValue() && !this.disabled()) {
      void this.resolveLabel(id, generation);
    }
  }

  private invalidateLabel(): number {
    ++this.labelGeneration;
    this.cancelLabel.next();
    return this.labelGeneration;
  }

  private async resolveLabel(id: string, generation: number): Promise<void> {
    try {
      const page = await firstValueFrom(this.load()(id, null).pipe(takeUntil(this.cancelLabel)));
      if (generation !== this.labelGeneration || this.value() !== id) return;
      const selected = page.items.find(item => item.id === id) ?? null;
      this.selection.set(selected);
      this.resolved.emit(selected);
    } catch {
      if (generation === this.labelGeneration) {
        this.selection.set(null);
        this.resolved.emit(null);
      }
    }
  }

  focus(): void {
    this.trigger().nativeElement.focus();
  }

  protected toggle(): void {
    if (this.open()) {
      this.close();
      return;
    }
    this.open.set(true);
    this.filter('');
  }

  protected filter(query: string): void {
    this.loadedPages = 0;
    this.query.set(query);
    this.rows.set([]);
    this.after.set(null);
    void this.fetch();
  }

  protected async fetch(refresh = false): Promise<void> {
    const generation = this.invalidate();
    const focused = this.trigger().nativeElement.ownerDocument.activeElement;
    const hadRowFocus = refresh && this.trigger().nativeElement.parentElement?.contains(focused);
    this.pending.set(true);
    this.failed.set(false);
    const query = this.query().trim();
    const depth = refresh ? Math.max(this.loadedPages, 1) : 1;
    const records = new Map((refresh ? [] : this.rows()).map(row => [row.id, row]));
    let cursor = refresh ? null : this.after();
    let pages = 0;
    try {
      do {
        const page = await firstValueFrom(this.load()(query, cursor).pipe(takeUntil(this.cancel)));
        if (generation !== this.generation) return;
        for (const row of page.items) records.set(row.id, row);
        cursor = page.nextCursor;
        pages++;
      } while (cursor && pages < depth);
      this.rows.set([...records.values()]);
      this.loadedPages = refresh ? pages : this.loadedPages + pages;
      this.after.set(cursor);
      if (hadRowFocus && focused) this.restoreFocusIfRemoved(focused);
    } catch {
      if (generation !== this.generation) return;
      if (refresh) {
        this.rows.set([]);
        this.after.set(null);
        this.loadedPages = 0;
        if (hadRowFocus && focused) this.restoreFocusIfRemoved(focused);
      }
      this.failed.set(true);
    } finally {
      if (generation === this.generation) this.pending.set(false);
    }
  }

  private restoreFocusIfRemoved(previous: Element): void {
    afterNextRender(() => {
      if (this.open() && !previous.isConnected && previous.ownerDocument.activeElement === previous.ownerDocument.body) {
        this.filterInput()?.nativeElement.focus();
      }
    }, { injector: this.injector });
  }

  protected select(item: IbRecordChoice | null): void {
    if (item && this.pending()) return;
    this.invalidateLabel();
    this.selection.set(this.retainSelection() ? item : null);
    this.picked.emit(item);
    this.close();
    this.focus();
  }

  protected dismiss(event: Event): void {
    if (!this.open()) return;
    event.preventDefault();
    event.stopPropagation();
    this.close();
    this.focus();
  }

  private close(): void {
    this.invalidate();
    this.open.set(false);
    this.pending.set(false);
    this.failed.set(false);
    this.rows.set([]);
    this.after.set(null);
    this.query.set('');
  }

  private invalidate(): number {
    ++this.generation;
    this.cancel.next();
    return this.generation;
  }
}
