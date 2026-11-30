import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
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
  readonly controlId = input<string>();
  readonly picked = output<IbRecordChoice | null>();

  protected readonly open = signal(false);
  protected readonly query = signal('');
  protected readonly rows = signal<readonly IbRecordChoice[]>([]);
  protected readonly selection = signal<IbRecordChoice | null>(null);
  protected readonly after = signal<string | null>(null);
  protected readonly pending = signal(false);
  protected readonly failed = signal(false);

  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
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
    if (changes['value'] && this.selection()?.id !== this.value()) this.selection.set(null);
    const generation = this.invalidateLabel();
    const id = this.value();
    if (id && !this.selection() && !this.valueLabel() && this.resolveValue() && !this.disabled()) {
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
      this.selection.set(page.items.find(item => item.id === id) ?? null);
    } catch {
      // A previously linked record can be inaccessible. Its label is disclosed only after a successful lookup.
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
    this.query.set(query);
    this.rows.set([]);
    this.after.set(null);
    void this.fetch();
  }

  protected async fetch(): Promise<void> {
    const generation = this.invalidate();
    this.pending.set(true);
    this.failed.set(false);
    try {
      const page = await firstValueFrom(this.load()(this.query().trim(), this.after()).pipe(takeUntil(this.cancel)));
      if (generation !== this.generation) return;
      const records = new Map(this.rows().map(row => [row.id, row]));
      for (const row of page.items) records.set(row.id, row);
      this.rows.set([...records.values()]);
      this.after.set(page.nextCursor);
    } catch {
      if (generation === this.generation) this.failed.set(true);
    } finally {
      if (generation === this.generation) this.pending.set(false);
    }
  }

  protected select(item: IbRecordChoice | null): void {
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
